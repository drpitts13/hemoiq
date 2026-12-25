using System;
using System.Collections.Generic;
using System.Linq;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>
    /// The laboratory's reaction grade scale: which of the built-in grades (<see cref="ReactionGrade.All"/>)
    /// are offered on the Reactions grid and in what order, and extra words accepted when a grade is typed
    /// or pasted ("neg" = 0, "+/-" = w+). Every grade and synonym stands for one built-in grade, which is
    /// what is stored and what the analysis reads; the scale changes entry only, never interpretation.
    /// Stored in <see cref="LabSettings.ReactionGradeScale"/> and <see cref="LabSettings.ReactionGradeSynonyms"/>.
    /// </summary>
    public sealed class GradeScale
    {
        /// <summary>Grades every scale keeps: 0 (Fill 0s, rule-outs) and NT (a blank cell).</summary>
        public static readonly IReadOnlyList<string> Required = new[] { ReactionGrade.Negative, ReactionGrade.NotTested };

        public const int MaxSynonymLength = 16;

        /// <summary>Grid shortcut keys that are not also grade spellings (W, H and 0–4 are, through <see cref="ReactionGrade.Normalize"/>).</summary>
        private static readonly IReadOnlyDictionary<string, string> KeyShortcuts =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["N"] = ReactionGrade.NotTested,
                ["M"] = ReactionGrade.MixedField,
            };

        /// <summary>The built-in scale: every grade in the usual order, no extra synonyms.</summary>
        public static GradeScale Default { get; } = new(ReactionGrade.All, new Dictionary<string, string>());

        private readonly Dictionary<string, string> _synonyms;

        /// <summary>Grades offered on the grid, in display order. Always holds 0 and NT.</summary>
        public IReadOnlyList<string> Grades { get; }

        /// <summary>Lab synonyms, word to built-in grade. Words match ignoring case.</summary>
        public IReadOnlyDictionary<string, string> Synonyms => _synonyms;

        private GradeScale(IEnumerable<string> grades, IDictionary<string, string> synonyms)
        {
            Grades = grades.ToList();
            _synonyms = new Dictionary<string, string>(synonyms, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>The scale in the settings. Entries that do not validate are left out, so a hand-edited file cannot break entry.</summary>
        public static GradeScale FromSettings(LabSettings settings) =>
            TryCreate(settings.ReactionGradeScale, settings.ReactionGradeSynonyms, null, out var scale, out _)
                ? scale
                : Lenient(settings.ReactionGradeScale, settings.ReactionGradeSynonyms);

        /// <summary>
        /// The built-in grade a typed or pasted value stands for, or null when this scale does not accept it.
        /// A blank value is NT. A grade left off the scale is refused, as is anything unrecognized.
        /// </summary>
        public string? Parse(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return ReactionGrade.NotTested;
            var text = raw.Trim();
            if (_synonyms.TryGetValue(text, out var mapped)) return mapped;
            var normalized = ReactionGrade.Normalize(text);
            return ReactionGrade.All.Contains(normalized, StringComparer.Ordinal) && Allows(normalized) ? normalized : null;
        }

        public bool Allows(string grade) => Grades.Contains(grade, StringComparer.Ordinal);

        /// <summary>A grade for a one-key shortcut, from a single-character synonym (letters and digits only), or null.</summary>
        public string? ForKey(char key)
        {
            if (!char.IsLetterOrDigit(key)) return null;
            return _synonyms.TryGetValue(key.ToString(), out var g) ? g : null;
        }

        /// <summary>"0, w+, 1+ … (blank = NT); also W = w+, neg = 0", for messages.</summary>
        public string Describe()
        {
            var text = string.Join(", ", Grades) + " (blank = NT)";
            if (_synonyms.Count > 0)
                text += "; also " + string.Join(", ", _synonyms.Select(kv => $"{kv.Key} = {kv.Value}"));
            return text;
        }

        public static string FormatGrades(IEnumerable<string> grades) => string.Join(", ", grades);

        public static string FormatSynonyms(IEnumerable<KeyValuePair<string, string>> synonyms) =>
            string.Join("; ", synonyms.Select(kv => $"{kv.Key} = {kv.Value}"));

        /// <summary>
        /// Validates the Preferences text. <paramref name="gradesText"/> lists grades in order, comma-separated
        /// (blank = every built-in grade). <paramref name="synonymsText"/> lists "word = grade" pairs separated by
        /// semicolons or new lines. Refuses an unknown grade, a duplicate, a scale without 0 or NT, a grade in
        /// <paramref name="gradesInUse"/> (stored reactions) that the scale would drop, a synonym for a grade off
        /// the scale, and a word that already means a different grade.
        /// </summary>
        public static bool TryCreate(string? gradesText, string? synonymsText, IEnumerable<string>? gradesInUse,
            out GradeScale scale, out List<string> problems)
        {
            problems = new List<string>();
            var grades = new List<string>();
            if (string.IsNullOrWhiteSpace(gradesText))
                grades.AddRange(ReactionGrade.All);
            else
            {
                foreach (var part in gradesText.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var token = part.Trim();
                    if (token.Length == 0) continue;
                    var g = ReactionGrade.Normalize(token);
                    if (!ReactionGrade.All.Contains(g, StringComparer.Ordinal))
                    {
                        problems.Add($"\"{token}\" is not a built-in grade ({string.Join(", ", ReactionGrade.All)}). Use a synonym to accept another word for one of them.");
                        continue;
                    }
                    if (grades.Contains(g, StringComparer.Ordinal))
                    {
                        problems.Add($"{g} is listed twice.");
                        continue;
                    }
                    grades.Add(g);
                }
            }
            foreach (var required in Required)
                if (!grades.Contains(required, StringComparer.Ordinal))
                    problems.Add($"The scale must keep {required}.");
            if (gradesInUse != null)
            {
                var dropped = gradesInUse
                    .Select(ReactionGrade.Normalize)
                    .Where(g => ReactionGrade.All.Contains(g, StringComparer.Ordinal) && !grades.Contains(g, StringComparer.Ordinal))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                foreach (var g in dropped)
                    problems.Add($"{g} is used in saved reactions and cannot be removed from the scale.");
            }

            var synonyms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (word, target, problem) in ParsePairs(synonymsText, MaxSynonymLength))
            {
                if (problem != null) { problems.Add(problem); continue; }
                var grade = ReactionGrade.Normalize(target);
                if (!ReactionGrade.All.Contains(grade, StringComparer.Ordinal))
                {
                    problems.Add($"Synonym \"{word}\": \"{target}\" is not a built-in grade.");
                    continue;
                }
                if (!grades.Contains(grade, StringComparer.Ordinal))
                {
                    problems.Add($"Synonym \"{word}\" maps to {grade}, which is not on the scale.");
                    continue;
                }
                var builtIn = ReactionGrade.Normalize(word);
                if (ReactionGrade.All.Contains(builtIn, StringComparer.Ordinal) && builtIn != grade)
                {
                    problems.Add($"Synonym \"{word}\" already means {builtIn}; it cannot also mean {grade}.");
                    continue;
                }
                if (KeyShortcuts.TryGetValue(word, out var keyGrade) && keyGrade != grade)
                {
                    problems.Add($"Synonym \"{word}\" is the Reactions-grid key for {keyGrade}; it cannot mean {grade}.");
                    continue;
                }
                if (synonyms.TryGetValue(word, out var existing))
                {
                    if (existing != grade)
                        problems.Add($"Synonym \"{word}\" is mapped to both {existing} and {grade}.");
                    continue;
                }
                synonyms[word] = grade;
            }

            scale = problems.Count == 0 ? new GradeScale(grades, synonyms) : Default;
            return problems.Count == 0;
        }

        private static GradeScale Lenient(string? gradesText, string? synonymsText)
        {
            TryCreate(gradesText, null, null, out var withGrades, out var gradeProblems);
            var grades = gradeProblems.Count == 0 ? withGrades.Grades : ReactionGrade.All;
            var synonyms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (word, target, problem) in ParsePairs(synonymsText, MaxSynonymLength))
            {
                if (problem != null) continue;
                var grade = ReactionGrade.Normalize(target);
                var builtIn = ReactionGrade.Normalize(word);
                if (!grades.Contains(grade, StringComparer.Ordinal)) continue;
                if (ReactionGrade.All.Contains(builtIn, StringComparer.Ordinal) && builtIn != grade) continue;
                if (KeyShortcuts.TryGetValue(word, out var keyGrade) && keyGrade != grade) continue;
                synonyms.TryAdd(word, grade);
            }
            return new GradeScale(grades, synonyms);
        }

        /// <summary>
        /// "name = value" pairs separated by semicolons or new lines. Names may not contain , ; = or tabs and are
        /// at most <paramref name="maxNameLength"/> characters.
        /// </summary>
        internal static IEnumerable<(string Name, string Value, string? Problem)> ParsePairs(string? text, int maxNameLength)
        {
            if (string.IsNullOrWhiteSpace(text)) yield break;
            foreach (var raw in text.Split(new[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var entry = raw.Trim();
                if (entry.Length == 0) continue;
                var eq = entry.IndexOf('=');
                if (eq <= 0 || eq == entry.Length - 1 || entry.IndexOf('=', eq + 1) >= 0)
                {
                    yield return (entry, "", $"\"{entry}\" is not in the form name = value.");
                    continue;
                }
                var name = entry[..eq].Trim();
                var value = entry[(eq + 1)..].Trim();
                if (name.Length == 0 || value.Length == 0)
                    yield return (entry, "", $"\"{entry}\" is not in the form name = value.");
                else if (name.Length > maxNameLength)
                    yield return (name, value, $"\"{name}\" is longer than {maxNameLength} characters.");
                else if (name.IndexOfAny(new[] { ',', '\t' }) >= 0)
                    yield return (name, value, $"\"{name}\" may not contain a comma or tab.");
                else
                    yield return (name, value, null);
            }
        }
    }
}

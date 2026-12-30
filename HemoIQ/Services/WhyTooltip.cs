using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>
    /// "Why" tooltips (round 2 #39) on candidate rows, rule-out rows, heat-map boxes and the slashed
    /// antigen cells of the Reactions grid. They show the Explain Analysis text itself: the antibody's
    /// <see cref="CandidateExplanation"/> from the analysis (built by <see cref="AnalysisExplainer"/>
    /// in the Explanation stage), or for one cell the lines of that explanation that cite the cell.
    /// Nothing here decides anything; it only selects and wraps text the analysis already produced.
    /// </summary>
    public static class WhyTooltip
    {
        public const int WrapWidth = 100;
        public const int MaxLines = 30;
        public const string Heading = "Why (Explain Analysis, evidence for review, not a diagnosis):";
        public const string MoreText = "… The full text is on Analysis > Explain.";

        /// <summary>The analysis' explanation of <paramref name="antibody"/> (anti-X or X), or null when the analysis did not consider it.</summary>
        public static CandidateExplanation? Find(AnalysisResult? result, string? antibody)
        {
            if (result == null || string.IsNullOrWhiteSpace(antibody)) return null;
            var name = antibody.StartsWith("anti-", StringComparison.Ordinal) ? antibody : "anti-" + antibody;
            var found = result.CandidateExplanations.FirstOrDefault(e => RuleoutPolicy.SameAntibody(e.Antibody, name));
            if (found != null) return found;
            // An analysis read back without its explanations: build the same explanation on demand.
            var considered = result.Suspected.Keys.Concat(result.RuledOut.Keys).Concat(result.RuleoutEvaluations.Select(r => r.Antibody))
                .Any(a => RuleoutPolicy.SameAntibody(a, name));
            return considered ? AnalysisExplainer.Explain(name, result) : null;
        }

        /// <summary>
        /// The plain-language reasoning line (round 3 #29) and the Explain Analysis narrative of the antibody,
        /// wrapped for a tooltip; null when there is no narrative.
        /// </summary>
        public static string? ForAntibody(AnalysisResult? result, string? antibody)
        {
            var exp = Find(result, antibody);
            if (exp == null || string.IsNullOrWhiteSpace(exp.Narrative)) return null;
            return Wrap(Text(exp));
        }

        /// <summary>The reasoning line, a blank line and the narrative (the narrative alone on results saved before #29).</summary>
        public static string Text(CandidateExplanation exp) =>
            string.IsNullOrWhiteSpace(exp.Reasoning)
                ? exp.Narrative
                : exp.Reasoning + Environment.NewLine + Environment.NewLine + exp.Narrative;

        /// <summary>True when an evidence line ("Panel A cell 3 (…)") is about that cell.</summary>
        public static bool CitesCell(string line, string? panelName, string cellNumber)
        {
            if (string.IsNullOrEmpty(line) || string.IsNullOrEmpty(cellNumber)) return false;
            var cell = $"cell {cellNumber} (";
            if (!string.IsNullOrWhiteSpace(panelName))
                return line.StartsWith($"{panelName} {cell}", StringComparison.Ordinal);
            return line.Contains(cell, StringComparison.Ordinal);
        }

        /// <summary>
        /// For one cell and antigen: the status of anti-<paramref name="antigen"/> and the Explain
        /// Analysis lines that cite this cell (rule-out, supporting, conflicting). Null when the analysis
        /// has no explanation of that antibody.
        /// </summary>
        public static string? ForCell(AnalysisResult? result, string antigen, string? panelName, string cellNumber)
        {
            var exp = Find(result, antigen);
            if (exp == null) return null;
            var sb = new StringBuilder();
            sb.AppendLine($"{exp.Antibody}: {exp.Status}");
            if (!string.IsNullOrWhiteSpace(exp.Reasoning)) sb.AppendLine(exp.Reasoning);
            void Section(string title, IEnumerable<string> lines)
            {
                var cited = lines.Where(l => CitesCell(l, panelName, cellNumber)).ToList();
                if (cited.Count == 0) return;
                sb.AppendLine(title);
                foreach (var l in cited) sb.AppendLine("  " + l);
            }
            var before = sb.Length;
            Section("Rule-out cells:", exp.RuleoutCells);
            Section("Supporting cells:", exp.SupportingCells);
            Section("Conflicting cells:", exp.ConflictingCells);
            if (sb.Length == before)
                sb.AppendLine($"This cell is not cited in the {exp.Antibody} evidence.");
            if (!string.IsNullOrWhiteSpace(exp.RuleoutCriteria)) sb.AppendLine(exp.RuleoutCriteria);
            if (!string.IsNullOrWhiteSpace(exp.RuleStatusNote)) sb.AppendLine(exp.RuleStatusNote);
            sb.Append("The full text is on Analysis > Explain.");
            return Wrap(sb.ToString());
        }

        /// <summary>A tooltip: the existing hint, then the heading and the why text (when there is one).</summary>
        public static string Compose(string? hint, string? why)
        {
            if (string.IsNullOrWhiteSpace(why)) return hint ?? string.Empty;
            return string.IsNullOrWhiteSpace(hint) ? Heading + Environment.NewLine + why : hint + Environment.NewLine + Environment.NewLine + Heading + Environment.NewLine + why;
        }

        /// <summary>Wraps long lines at word boundaries and keeps at most <see cref="MaxLines"/> lines.</summary>
        public static string Wrap(string text, int width = WrapWidth, int maxLines = MaxLines)
        {
            var output = new List<string>();
            foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
            {
                var line = raw.TrimEnd();
                var indent = new string(' ', line.Length - line.TrimStart().Length);
                while (line.Length > width)
                {
                    var cut = line.LastIndexOf(' ', width);
                    if (cut <= indent.Length + 2) cut = width;
                    output.Add(line[..cut].TrimEnd());
                    line = indent + "  " + line[cut..].TrimStart();
                }
                output.Add(line);
            }
            while (output.Count > 0 && output[^1].Length == 0) output.RemoveAt(output.Count - 1);
            if (output.Count > maxLines)
            {
                output = output.Take(maxLines - 1).ToList();
                output.Add(MoreText);
            }
            return string.Join(Environment.NewLine, output);
        }
    }
}

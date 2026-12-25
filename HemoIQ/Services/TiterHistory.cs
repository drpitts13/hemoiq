using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>One point of a patient's titer history for one antibody.</summary>
    public sealed class TiterHistoryEntry
    {
        public string Antibody { get; init; } = string.Empty;
        public string Accession { get; init; } = string.Empty;
        /// <summary>Collection date of the specimen (yyyy-MM-dd), or its received/created date when collection was not recorded.</summary>
        public string CollectionDate { get; init; } = string.Empty;
        public string TestedOn { get; init; } = string.Empty;
        public string Method { get; init; } = string.Empty;
        public int Titer { get; init; }
        public int? Score { get; init; }
        /// <summary>"Recorded titer" or "Titer grid (run label)".</summary>
        public string Source { get; init; } = string.Empty;
        /// <summary>Recorded titer id (for deletion); null for a titer read from the reaction grid.</summary>
        public int? TiterId { get; init; }
        public string? Notes { get; init; }

        /// <summary>The same antibody and method on the previous specimen, when there is one.</summary>
        public TiterHistoryEntry? Previous { get; set; }
        /// <summary>Two or more doubling dilutions (fourfold or more) above <see cref="Previous"/>.</summary>
        public bool FourfoldRise { get; set; }
        /// <summary>Change from the previous specimen in doubling dilutions (+2 = fourfold rise); null without one.</summary>
        public int? DilutionStepsChange { get; set; }
        /// <summary>The lab's critical titer for this antibody; null when none is set.</summary>
        public int? CriticalTiter { get; set; }
        public bool AtOrAboveCritical => CriticalTiter is int c && Titer >= c;

        public string TiterDisplay => $"1:{Titer.ToString(CultureInfo.InvariantCulture)}";
        public string ScoreDisplay => Score?.ToString(CultureInfo.InvariantCulture) ?? "";

        /// <summary>The flag column: critical titer, fourfold rise, or blank.</summary>
        public string Flag
        {
            get
            {
                var parts = new List<string>();
                if (AtOrAboveCritical)
                    parts.Add($"AT/ABOVE CRITICAL TITER ({CriticalTiter!.Value.ToString(CultureInfo.InvariantCulture)})");
                if (FourfoldRise && Previous != null)
                    parts.Add($"FOURFOLD RISE from {Previous.TiterDisplay} ({Previous.Accession}, {Previous.CollectionDate})");
                return string.Join("; ", parts);
            }
        }

        public bool IsFlagged => AtOrAboveCritical || FourfoldRise;
    }

    /// <summary>
    /// Builds a patient's titer history per antibody from every specimen with the same MRN, sorted
    /// by collection date, and flags a rise of two or more doubling dilutions (fourfold) from the
    /// previous specimen titrated by the same method, and titers at or above the lab's critical
    /// titer. Titers measured by different methods are never compared with each other.
    /// Decision support: the laboratory decides what a rise or a critical titer means for the patient.
    /// </summary>
    public static class TiterHistory
    {
        public const int MaxTiter = 4096;
        public const int MaxScore = 300;
        public const int MaxMethodLength = 40;

        /// <summary>Methods offered in the Record titer dialog (free text is also accepted).</summary>
        public static readonly IReadOnlyList<string> SuggestedMethods = new[]
        {
            "Tube IAT (saline)", "Tube IAT (LISS)", "Tube IAT (PEG)", "Gel IAT", "Solid phase", "Titer grid",
        };

        /// <summary>Method used for titers read from the Dil1–Dil128 reaction columns.</summary>
        public const string GridMethod = "Titer grid";

        /// <summary>
        /// Checks and normalizes a titer before it is stored: a known antigen, a two-fold dilution,
        /// a score in range, a method, and a test date that is not in the future (blank = today).
        /// </summary>
        public static TiterResult Validate(TiterResult t, DateTime today)
        {
            var key = PatientHistory.AntibodyKey(t.Antibody)
                      ?? throw new ArgumentException("Enter the antibody titrated, for example anti-D.");
            var antigen = key[5..];
            if (!AntigenConstants.AllKnownAntigens.Contains(antigen, StringComparer.Ordinal))
                throw new ArgumentException($"'{antigen}' is not a recognized antigen. Enter the antibody as anti-D, anti-K, anti-c …");
            if (t.Titer < 1 || t.Titer > MaxTiter || (t.Titer & (t.Titer - 1)) != 0)
                throw new ArgumentException($"A titer is the reciprocal of a two-fold dilution: 1, 2, 4, 8 … {MaxTiter}.");
            if (t.Score is int s && (s < 0 || s > MaxScore))
                throw new ArgumentException($"The titration score must be between 0 and {MaxScore}.");
            var method = (t.Method ?? string.Empty).Trim();
            if (method.Length == 0) throw new ArgumentException("Enter the titration method, for example Tube IAT (saline).");
            if (method.Length > MaxMethodLength) throw new ArgumentException($"The method cannot be longer than {MaxMethodLength} characters.");
            var testedOn = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(t.TestedOn))
            {
                if (!DateTime.TryParse(t.TestedOn.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    throw new ArgumentException($"Test date '{t.TestedOn}' is not a valid date.");
                if (d.Date > today.Date) throw new ArgumentException("The test date cannot be in the future.");
                testedOn = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            var notes = string.IsNullOrWhiteSpace(t.Notes) ? null : t.Notes.Trim();
            if (notes is { Length: > 500 }) throw new ArgumentException("Titer notes cannot be longer than 500 characters.");
            return new TiterResult
            {
                Id = t.Id, SpecimenId = t.SpecimenId, Antibody = key, Method = method, Titer = t.Titer,
                Score = t.Score, TestedOn = testedOn, Notes = notes,
            };
        }

        /// <summary>The weight of one tube's grade in a titration score: 4+ 12, 3+ 10, 2+ 8, 1+ 5, w+ 2, otherwise 0.</summary>
        public static int GradeScore(string? grade) => ReactionGrade.Normalize(grade) switch
        {
            ReactionGrade.Four => 12,
            ReactionGrade.Three => 10,
            ReactionGrade.Two => 8,
            ReactionGrade.One => 5,
            ReactionGrade.Weak => 2,
            _ => 0,
        };

        /// <summary>
        /// The endpoint and score of one cell's serial-dilution grades (Dil1 … Dil128 extra phases):
        /// the highest dilution with a positive grade, and the sum of the tube scores. Null when no
        /// dilution column was graded positive.
        /// </summary>
        public static (int Titer, int Score)? FromDilutionGrades(IEnumerable<KeyValuePair<string, string>> extraPhases)
        {
            int? endpoint = null;
            var score = 0;
            foreach (var (phase, grade) in extraPhases)
            {
                if (!ExtraPhaseParser.TryParseDilution(phase, out var dilution)) continue;
                if (!ReactionGrade.IsPositive(grade) || ReactionGrade.IsSpecial(grade)) continue;
                score += GradeScore(grade);
                if (endpoint == null || dilution > endpoint) endpoint = dilution;
            }
            return endpoint == null ? null : (endpoint.Value, score);
        }

        /// <summary>yyyy-MM-dd of when the specimen was collected (falls back to received, then created).</summary>
        public static string CollectionDate(Specimen s)
        {
            var raw = s.CollectedAt ?? s.ReceivedAt ?? s.CreatedDate;
            return string.IsNullOrEmpty(raw) ? string.Empty : raw.Split(' ', 'T')[0];
        }

        /// <summary>
        /// Titers read from the reaction grid of one specimen: when its confirmed identification
        /// is exactly one antibody, each run with graded dilution columns gives the strongest
        /// cell's endpoint. With no or several confirmed antibodies the grid titer cannot be
        /// attributed and is left out (record it with Record titer instead).
        /// </summary>
        public static List<TiterHistoryEntry> GridTiters(DatabaseService db, Specimen s)
        {
            var list = new List<TiterHistoryEntry>();
            var confirmed = FinalAntibodyParser.Split(s.FinalAntibodies)
                .Select(PatientHistory.AntibodyKey).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
            if (confirmed.Count != 1) return list;
            foreach (var run in db.GetAllSpecimenRuns(s.AccessionNumber))
            {
                (int Titer, int Score)? best = null;
                foreach (var rxn in db.GetReactions(run.RunId))
                {
                    if (FromDilutionGrades(rxn.ExtraPhases) is not { } t) continue;
                    if (best == null || t.Titer > best.Value.Titer || (t.Titer == best.Value.Titer && t.Score > best.Value.Score))
                        best = t;
                }
                if (best == null) continue;
                list.Add(new TiterHistoryEntry
                {
                    Antibody = confirmed[0],
                    Accession = s.AccessionNumber,
                    CollectionDate = CollectionDate(s),
                    TestedOn = run.CreatedDate.Split(' ', 'T')[0],
                    Method = GridMethod,
                    Titer = best.Value.Titer,
                    Score = best.Value.Score,
                    Source = $"Titer grid ({run.PanelName}, {run.DisplayLabel})",
                });
            }
            return list;
        }

        /// <summary>
        /// Assembles entries from recorded titers and grid titers for the given specimens (one
        /// patient), sorted by antibody, then collection date, then test date; and sets the
        /// previous-specimen comparison, fourfold-rise flag and critical titer on each.
        /// </summary>
        public static List<TiterHistoryEntry> Assemble(IEnumerable<Specimen> specimens, IEnumerable<TiterResult> recorded,
            IEnumerable<TiterHistoryEntry> gridEntries, CriticalTiterTable critical)
        {
            var byAccession = specimens.GroupBy(s => s.AccessionNumber, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var entries = new List<TiterHistoryEntry>();
            foreach (var t in recorded)
            {
                if (!byAccession.TryGetValue(t.SpecimenId, out var s)) continue;
                entries.Add(new TiterHistoryEntry
                {
                    Antibody = PatientHistory.AntibodyKey(t.Antibody) ?? t.Antibody,
                    Accession = t.SpecimenId,
                    CollectionDate = CollectionDate(s),
                    TestedOn = t.TestedOn,
                    Method = t.Method.Trim(),
                    Titer = t.Titer,
                    Score = t.Score,
                    Source = "Recorded titer",
                    TiterId = t.Id,
                    Notes = t.Notes,
                });
            }
            entries.AddRange(gridEntries.Where(e => byAccession.ContainsKey(e.Accession)));
            var sorted = entries
                .OrderBy(e => e.Antibody, StringComparer.Ordinal)
                .ThenBy(e => e.CollectionDate, StringComparer.Ordinal)
                .ThenBy(e => e.TestedOn, StringComparer.Ordinal)
                .ThenBy(e => e.Accession, StringComparer.Ordinal)
                .ToList();
            MarkChanges(sorted);
            foreach (var e in sorted) e.CriticalTiter = critical.For(e.Antibody);
            return sorted;
        }

        /// <summary>
        /// For each entry, finds the latest earlier entry for the same antibody and method on a
        /// different specimen, and flags a rise of two or more doubling dilutions. Entries must be in
        /// collection order.
        /// </summary>
        public static void MarkChanges(IReadOnlyList<TiterHistoryEntry> ordered)
        {
            foreach (var group in ordered.GroupBy(e => (e.Antibody, Method: e.Method.Trim().ToUpperInvariant())))
            {
                var list = group.ToList();
                for (int i = 0; i < list.Count; i++)
                {
                    var current = list[i];
                    TiterHistoryEntry? previous = null;
                    for (int j = i - 1; j >= 0; j--)
                    {
                        if (string.Equals(list[j].Accession, current.Accession, StringComparison.Ordinal)) continue;
                        previous = list[j];
                        break;
                    }
                    current.Previous = previous;
                    if (previous == null) continue;
                    var steps = DilutionSteps(previous.Titer, current.Titer);
                    current.DilutionStepsChange = steps;
                    current.FourfoldRise = steps >= 2;
                }
            }
        }

        /// <summary>Doubling dilutions from <paramref name="from"/> to <paramref name="to"/> (16 → 64 is +2).</summary>
        public static int DilutionSteps(int from, int to) =>
            (int)Math.Round(Math.Log2(Math.Max(1, to)) - Math.Log2(Math.Max(1, from)));

        /// <summary>The patient's full history for the specimen's MRN (or only this specimen without an MRN).</summary>
        public static List<TiterHistoryEntry> ForPatient(DatabaseService db, Specimen specimen, CriticalTiterTable critical)
        {
            var mrn = PatientHistory.NormalizeMrn(specimen.Mrn);
            var specimens = mrn == null ? new List<Specimen> { specimen } : db.GetSpecimensByMrn(mrn);
            if (!specimens.Any(s => s.AccessionNumber == specimen.AccessionNumber)) specimens.Add(specimen);
            var recorded = mrn == null ? db.GetTiterResults(specimen.AccessionNumber) : db.GetTiterResultsByMrn(mrn);
            var grid = specimens.SelectMany(s => GridTiters(db, s)).ToList();
            return Assemble(specimens, recorded, grid, critical);
        }

        /// <summary>
        /// Worklist items for open specimens whose own titer is at or above the lab's critical
        /// titer: recorded titers, and grid titers of specimens with one confirmed antibody.
        /// </summary>
        public static List<WorklistItem> WorklistItems(DatabaseService db, IReadOnlyList<Specimen> open, CriticalTiterTable critical)
        {
            var items = new List<WorklistItem>();
            if (critical.Values.Count == 0 || open.Count == 0) return items;
            var recorded = db.GetAllTiterResults().ToLookup(t => t.SpecimenId, StringComparer.Ordinal);
            foreach (var s in open)
            {
                var grid = FinalAntibodyParser.Split(s.FinalAntibodies).Count == 1 ? GridTiters(db, s) : new List<TiterHistoryEntry>();
                if (!recorded.Contains(s.AccessionNumber) && grid.Count == 0) continue;
                var entries = Assemble(new[] { s }, recorded[s.AccessionNumber], grid, critical)
                    .Where(e => e.AtOrAboveCritical).ToList();
                if (entries.Count == 0) continue;
                items.Add(new WorklistItem
                {
                    Kind = WorklistKind.CriticalTiter,
                    KindLabel = "Critical titer",
                    Title = s.AccessionNumber,
                    Detail = string.Join(" ", entries.Select(e =>
                        $"{e.Antibody} {e.TiterDisplay} ({e.Method}, tested {e.TestedOn}) is at or above the lab's critical titer of " +
                        $"{e.CriticalTiter!.Value.ToString(CultureInfo.InvariantCulture)}.")) +
                        " Follow the laboratory's protocol (for example notify the provider). Decision support, not a diagnosis.",
                    UrgencyLabel = "Notify",
                    SortOrder = 1,
                    AccessionNumber = s.AccessionNumber,
                    TargetTab = "Specimens",
                });
            }
            return items;
        }

        /// <summary>
        /// The banner line for a specimen: its own titers at or above the critical titer and its
        /// fourfold rises, or null when there is nothing to flag.
        /// </summary>
        public static string? Banner(IEnumerable<TiterHistoryEntry> history, string accession)
        {
            var own = history.Where(e => e.Accession == accession && e.IsFlagged).ToList();
            if (own.Count == 0) return null;
            var parts = own.Select(e => $"{e.Antibody} {e.TiterDisplay} ({e.Method}): {e.Flag}");
            return "TITER ALERT (decision support, review with the medical director's protocol): " + string.Join(" | ", parts);
        }
    }

    /// <summary>
    /// The lab's critical titers per antibody (Preferences, "Critical titers"), written as
    /// "anti-D=16; anti-K=8". An antibody without an entry has no critical titer.
    /// </summary>
    public sealed class CriticalTiterTable
    {
        /// <summary>The default: anti-D 16 and anti-K 8 (commonly used values; the laboratory sets its own).</summary>
        public const string Default = "anti-D=16; anti-K=8";

        private readonly Dictionary<string, int> _values;

        private CriticalTiterTable(Dictionary<string, int> values) => _values = values;

        public static readonly CriticalTiterTable Empty = new(new Dictionary<string, int>(StringComparer.Ordinal));

        public IReadOnlyDictionary<string, int> Values => _values;

        public int? For(string antibody) =>
            PatientHistory.AntibodyKey(antibody) is string key && _values.TryGetValue(key, out var v) ? v : null;

        /// <summary>Parses the setting; unreadable entries are refused with a reason.</summary>
        public static bool TryParse(string? text, out CriticalTiterTable table, out string? problem)
        {
            problem = null;
            var values = new Dictionary<string, int>(StringComparer.Ordinal);
            table = Empty;
            foreach (var raw in (text ?? string.Empty).Split(new[] { ';', ',', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var part = raw.Trim();
                if (part.Length == 0) continue;
                var eq = part.IndexOfAny(new[] { '=', ':' });
                if (eq <= 0)
                {
                    problem = $"'{part}' should look like anti-D=16";
                    return false;
                }
                var key = PatientHistory.AntibodyKey(part[..eq].Trim());
                if (key == null || !AntigenConstants.AllKnownAntigens.Contains(key[5..], StringComparer.Ordinal))
                {
                    problem = $"'{part[..eq].Trim()}' is not an antibody to a recognized antigen";
                    return false;
                }
                var number = part[(eq + 1)..].Trim();
                if (number.StartsWith("1:", StringComparison.Ordinal)) number = number[2..];
                if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ||
                    v < 1 || v > TiterHistory.MaxTiter || (v & (v - 1)) != 0)
                {
                    problem = $"the critical titer for {key} must be a two-fold dilution (1, 2, 4 … {TiterHistory.MaxTiter})";
                    return false;
                }
                if (!values.TryAdd(key, v))
                {
                    problem = $"{key} is listed twice";
                    return false;
                }
            }
            table = new CriticalTiterTable(values);
            return true;
        }

        /// <summary>The table from the setting, empty when the setting cannot be read.</summary>
        public static CriticalTiterTable From(string? text) => TryParse(text, out var t, out _) ? t : Empty;

        /// <summary>Canonical text: "anti-D=16; anti-K=8".</summary>
        public string Format() => string.Join("; ",
            _values.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value.ToString(CultureInfo.InvariantCulture)}"));
    }
}

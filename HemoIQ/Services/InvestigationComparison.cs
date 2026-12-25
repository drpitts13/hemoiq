using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>What one investigation shows, for the side-by-side comparison.</summary>
    public sealed class InvestigationSnapshot
    {
        public string Accession { get; init; } = string.Empty;
        public string Date { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public IReadOnlyList<string> Panels { get; init; } = Array.Empty<string>();
        /// <summary>The confirmed identification, or empty.</summary>
        public IReadOnlyList<string> FinalAntibodies { get; init; } = Array.Empty<string>();
        /// <summary>Suspected antibodies with their scores (0–1) from the last stored analysis.</summary>
        public IReadOnlyList<(string Antibody, double Score)> Suspected { get; init; } = Array.Empty<(string, double)>();
        public IReadOnlyList<string> RuledOut { get; init; } = Array.Empty<string>();
        public string? Phenotype { get; init; }
        public string Dat { get; init; } = string.Empty;
        /// <summary>Autocontrol result: "negative", "positive (2+ AHG)", or "not tested".</summary>
        public string Autocontrol { get; init; } = string.Empty;
        public IReadOnlyList<string> Titers { get; init; } = Array.Empty<string>();
        public string Comments { get; init; } = string.Empty;

        /// <summary>The antibodies this investigation found: the confirmed call, else the suspected list.</summary>
        public IReadOnlyList<string> Antibodies => FinalAntibodies.Count > 0
            ? FinalAntibodies
            : Suspected.Select(s => s.Antibody).ToList();

        public bool HasFindings => FinalAntibodies.Count > 0 || Suspected.Count > 0 || RuledOut.Count > 0;
    }

    /// <summary>One attribute row of the comparison: a value per investigation and whether they differ.</summary>
    public sealed class ComparisonRow
    {
        public string Label { get; init; } = string.Empty;
        public IReadOnlyList<string> Values { get; init; } = Array.Empty<string>();
        public bool Differs { get; init; }
        public string Value(int i) => i < Values.Count ? Values[i] : string.Empty;
    }

    public enum ComparisonFindingKind
    {
        NewAntibody,
        NoLongerDetected,
        PhenotypeChange,
        DatChange,
    }

    public sealed record ComparisonFinding(ComparisonFindingKind Kind, string Text);

    public sealed class InvestigationComparisonResult
    {
        /// <summary>Oldest first.</summary>
        public IReadOnlyList<InvestigationSnapshot> Columns { get; init; } = Array.Empty<InvestigationSnapshot>();
        public IReadOnlyList<ComparisonRow> Rows { get; init; } = Array.Empty<ComparisonRow>();
        public IReadOnlyList<ComparisonFinding> Findings { get; init; } = Array.Empty<ComparisonFinding>();
    }

    /// <summary>
    /// Side-by-side comparison of two to four investigations of one patient (read-only). Lists
    /// each attribute per investigation and points out differences between consecutive
    /// investigations: a new antibody, an antibody no longer detected (antibodies can fall below
    /// detection), a phenotype change (which can signal a sample from the wrong patient, or recent
    /// transfusion), and a DAT change. Decision support; the technologist reviews each difference.
    /// </summary>
    public static class InvestigationComparison
    {
        public const int MinColumns = 2;
        public const int MaxColumns = 4;

        public static InvestigationComparisonResult Compare(IEnumerable<InvestigationSnapshot> snapshots)
        {
            var cols = snapshots.OrderBy(s => s.Date, StringComparer.Ordinal).ThenBy(s => s.Accession, StringComparer.Ordinal).ToList();
            if (cols.Count < MinColumns || cols.Count > MaxColumns)
                throw new ArgumentException($"Choose {MinColumns} to {MaxColumns} investigations to compare.");

            ComparisonRow Row(string label, Func<InvestigationSnapshot, string> value)
            {
                var values = cols.Select(value).ToList();
                return new ComparisonRow { Label = label, Values = values, Differs = values.Distinct(StringComparer.Ordinal).Count() > 1 };
            }

            static string List(IEnumerable<string> items, string empty = "—") =>
                items.Any() ? string.Join(", ", items) : empty;

            var rows = new List<ComparisonRow>
            {
                Row("Date", c => c.Date),
                Row("Status", c => c.Status),
                Row("Panels", c => List(c.Panels)),
                Row("Final identification", c => List(c.FinalAntibodies, "not confirmed")),
                Row("Suspected (score)", c => List(c.Suspected.Select(s => $"{s.Antibody} {(s.Score * 100).ToString("0", CultureInfo.InvariantCulture)}%"))),
                Row("Ruled out", c => List(c.RuledOut)),
                Row("Phenotype", c => string.IsNullOrWhiteSpace(c.Phenotype) ? "—" : c.Phenotype!.Trim()),
                Row("DAT", c => c.Dat),
                Row("Autocontrol", c => c.Autocontrol),
                Row("Titers", c => List(c.Titers)),
                Row("Comments", c => string.IsNullOrWhiteSpace(c.Comments) ? "—" : c.Comments),
            };
            return new InvestigationComparisonResult { Columns = cols, Rows = rows, Findings = Findings(cols) };
        }

        /// <summary>Differences between each investigation and the ones before it, oldest first.</summary>
        public static List<ComparisonFinding> Findings(IReadOnlyList<InvestigationSnapshot> ordered)
        {
            var findings = new List<ComparisonFinding>();
            for (int i = 1; i < ordered.Count; i++)
            {
                var prev = ordered[i - 1];
                var cur = ordered[i];
                var earlier = ordered.Take(i).SelectMany(s => s.Antibodies).Select(PatientHistory.AntibodyKey).OfType<string>()
                    .ToHashSet(StringComparer.Ordinal);
                var current = cur.Antibodies.Select(PatientHistory.AntibodyKey).OfType<string>().ToHashSet(StringComparer.Ordinal);
                var previous = prev.Antibodies.Select(PatientHistory.AntibodyKey).OfType<string>().ToHashSet(StringComparer.Ordinal);
                foreach (var ab in current.Where(a => !earlier.Contains(a)).OrderBy(a => a, StringComparer.Ordinal))
                    findings.Add(new ComparisonFinding(ComparisonFindingKind.NewAntibody,
                        $"New antibody on {cur.Accession} ({cur.Date}): {ab} was not found on the earlier investigation(s)."));
                if (cur.HasFindings)
                    foreach (var ab in previous.Where(a => !current.Contains(a)).OrderBy(a => a, StringComparer.Ordinal))
                        findings.Add(new ComparisonFinding(ComparisonFindingKind.NoLongerDetected,
                            $"{ab} found on {prev.Accession} ({prev.Date}) is not detected on {cur.Accession} ({cur.Date}). " +
                            "Antibodies can fall below detection; keep providing antigen-negative units."));
                foreach (var (antigen, before, after) in PhenotypeDifferences(prev.Phenotype, cur.Phenotype))
                    findings.Add(new ComparisonFinding(ComparisonFindingKind.PhenotypeChange,
                        $"Phenotype change: {antigen}{before} on {prev.Accession}, {antigen}{after} on {cur.Accession}. " +
                        "Check for a sample from the wrong patient (wrong blood in tube), recent transfusion or transplant before reporting."));
                var prevDat = DatState(prev.Dat);
                var curDat = DatState(cur.Dat);
                if (prevDat != null && curDat != null && prevDat != curDat)
                    findings.Add(new ComparisonFinding(ComparisonFindingKind.DatChange,
                        $"DAT changed from {prev.Dat} ({prev.Accession}) to {cur.Dat} ({cur.Accession})."));
            }
            return findings;
        }

        /// <summary>Antigens typed + on one phenotype and − on the other (case-sensitive antigen names).</summary>
        public static List<(string Antigen, string Before, string After)> PhenotypeDifferences(string? before, string? after)
        {
            var list = new List<(string, string, string)>();
            if (string.IsNullOrWhiteSpace(before) || string.IsNullOrWhiteSpace(after)) return list;
            var a = PatientTypingParser.Parse(before, null, null).Antigens;
            var b = PatientTypingParser.Parse(after, null, null).Antigens;
            foreach (var antigen in AntigenConstants.AllKnownAntigens)
            {
                if (!a.TryGetValue(antigen, out var va) || !b.TryGetValue(antigen, out var vb)) continue;
                var pa = Sign(va);
                var pb = Sign(vb);
                if (pa != null && pb != null && pa != pb) list.Add((antigen, pa, pb));
            }
            return list;
        }

        private static string? Sign(string v) => v.Trim() switch
        {
            "+" => "+",
            "-" or "−" or "–" or "0" => "−",
            _ => null,
        };

        private static string? DatState(string dat)
        {
            var t = (dat ?? string.Empty).Trim();
            if (t.Length == 0 || t.StartsWith("Not", StringComparison.OrdinalIgnoreCase) || t == "—") return null;
            if (t.Contains("positive", StringComparison.OrdinalIgnoreCase) || t.Contains('+')) return "positive";
            if (t.Contains("negative", StringComparison.OrdinalIgnoreCase)) return "negative";
            return null;
        }

        /// <summary>Reads an investigation from the database for the comparison.</summary>
        public static InvestigationSnapshot Snapshot(DatabaseService db, Specimen s, IReadOnlyList<TiterHistoryEntry> patientTiters)
        {
            var panels = db.GetSpecimenPanels(s.AccessionNumber)
                .Select(p => p.LotNumber == null ? p.Name : $"{p.Name} (lot {p.LotNumber})").ToList();
            var comments = new List<string>();
            if (!string.IsNullOrWhiteSpace(s.FinalComment)) comments.Add("Final: " + s.FinalComment!.Trim());
            if (!string.IsNullOrWhiteSpace(s.Notes)) comments.Add("Notes: " + s.Notes!.Trim());
            return new InvestigationSnapshot
            {
                Accession = s.AccessionNumber,
                Date = TiterHistory.CollectionDate(s),
                Status = s.IsCancelled ? "Cancelled" : s.HasFinalCall ? (s.IsReviewed ? "Confirmed, reviewed" : "Confirmed") : "Open",
                Panels = panels,
                FinalAntibodies = FinalAntibodyParser.Split(s.FinalAntibodies),
                Suspected = db.GetSpecimenAntibodies(s.AccessionNumber)
                    .OrderByDescending(a => a.Probability).Select(a => (a.Antibody, a.Probability)).ToList(),
                RuledOut = db.GetSpecimenRuleouts(s.AccessionNumber).Select(r => r.Antibody)
                    .OrderBy(a => a, StringComparer.Ordinal).ToList(),
                Phenotype = s.Phenotype,
                Dat = s.DatDisplay,
                Autocontrol = Autocontrol(db, s.AccessionNumber),
                Titers = patientTiters.Where(t => t.Accession == s.AccessionNumber)
                    .Select(t => $"{t.Antibody} {t.TiterDisplay} ({t.Method})").ToList(),
                Comments = string.Join("; ", comments),
            };
        }

        /// <summary>The autocontrol across the specimen's runs: positive phases or negative.</summary>
        public static string Autocontrol(DatabaseService db, string accession)
        {
            var tested = false;
            var positive = new List<string>();
            foreach (var run in db.GetAllSpecimenRuns(accession))
            {
                var ac = db.GetReactions(run.RunId).FirstOrDefault(r => string.Equals(r.CellNumber, "AC", StringComparison.OrdinalIgnoreCase));
                if (ac == null) continue;
                foreach (var (phase, grade) in new[] { ("IS", ac.IS), ("37", ac.C37), ("AHG", ac.AHG) })
                {
                    if (ReactionGrade.IsNotTested(grade)) continue;
                    tested = true;
                    if (ReactionGrade.IsPositive(grade)) positive.Add($"{ReactionGrade.Normalize(grade)} {phase}");
                }
            }
            if (!tested) return "not tested";
            return positive.Count == 0 ? "negative" : "positive (" + string.Join(", ", positive.Distinct(StringComparer.Ordinal)) + ")";
        }

        /// <summary>Builds the comparison for the chosen accessions of one patient.</summary>
        public static InvestigationComparisonResult ForAccessions(DatabaseService db, IReadOnlyList<string> accessions, CriticalTiterTable critical)
        {
            var specimens = accessions.Select(a => db.GetSpecimen(a) ?? throw new ArgumentException($"Specimen {a} not found.")).ToList();
            var titers = specimens.Count == 0 ? new List<TiterHistoryEntry>() : TiterHistory.ForPatient(db, specimens[0], critical);
            return Compare(specimens.Select(s => Snapshot(db, s, titers)));
        }
    }
}

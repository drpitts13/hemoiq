using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>One cell of the panel a survey specimen was tested with: its number and antigen typings.</summary>
    public sealed class ProficiencyCell
    {
        public string CellNumber { get; set; } = string.Empty;
        public Dictionary<string, string> Antigens { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>The snapshot of the tested panel kept with a survey case.</summary>
    public sealed class ProficiencyPanel
    {
        public string Name { get; set; } = string.Empty;
        public string? LotNumber { get; set; }
        public string? Vendor { get; set; }
        public bool IncludeAc { get; set; }
        public List<ProficiencyCell> Cells { get; set; } = new();

        public string Display => string.IsNullOrWhiteSpace(Name) ? "(no panel)" : $"{Name} lot {LotNumber}".Trim();
    }

    /// <summary>The grades of one cell (IS, 37 °C, AHG, check cells).</summary>
    public sealed class ProficiencyGradeRow
    {
        public string CellNumber { get; set; } = string.Empty;
        public string IS { get; set; } = string.Empty;
        public string C37 { get; set; } = string.Empty;
        public string AHG { get; set; } = string.Empty;
        public string CC { get; set; } = string.Empty;

        public bool HasAnyGrade => !string.IsNullOrWhiteSpace(IS) || !string.IsNullOrWhiteSpace(C37) || !string.IsNullOrWhiteSpace(AHG);
    }

    /// <summary>The laboratory's answer against the provider's graded answer.</summary>
    public sealed record ProficiencyComparison(bool Agrees, IReadOnlyList<string> Expected, IReadOnlyList<string> Reported,
        IReadOnlyList<string> Missed, IReadOnlyList<string> Extra)
    {
        public string Summary => Agrees
            ? "The laboratory's answer agrees with the graded answer."
            : "The answers differ." + (Missed.Count > 0 ? " Not reported: " + string.Join(", ", Missed) + "." : "")
                                    + (Extra.Count > 0 ? " Reported but not in the graded answer: " + string.Join(", ", Extra) + "." : "");
    }

    /// <summary>One technologist's proficiency record (graded cases only).</summary>
    public sealed record ProficiencyTrendRow(string Technologist, string Period, int Graded, int Acceptable, int Agreeing, string LastGraded)
    {
        public int AcceptablePercent => Graded == 0 ? 0 : (int)Math.Round(100.0 * Acceptable / Graded, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Proficiency-testing (CAP survey) mode (#50). A survey case lives in the laboratory database but in its
    /// own table (<c>proficiency_surveys</c>), never among clinical specimens, so it is never on the Worklist,
    /// in analytics or reports, and never sent to the LIS. It is not training either: training workspaces are
    /// separate throw-away databases, while survey results are permanent, audited laboratory records.
    /// <para>
    /// Analysis of a survey case runs on an in-memory copy of its panel and grades (<see cref="Analyze"/>), so
    /// it touches no clinical data. As everywhere in HemoIQ, the analysis is evidence for the technologist,
    /// not the answer: the technologist records the laboratory's answer.
    /// </para>
    /// </summary>
    public static class ProficiencyTesting
    {
        private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

        /// <summary>Answers that mean "no antibody detected".</summary>
        private static readonly string[] NoneWords = { "none", "negative", "no antibody", "no antibodies", "nad", "no antibody detected", "neg" };

        public static string ToJson(ProficiencyPanel panel) => JsonSerializer.Serialize(panel);

        public static string ToJson(IEnumerable<ProficiencyGradeRow> grades) => JsonSerializer.Serialize(grades.ToList());

        public static ProficiencyPanel ParsePanel(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new ProficiencyPanel();
            var panel = JsonSerializer.Deserialize<ProficiencyPanel>(json, Json) ?? new ProficiencyPanel();
            // Antigen names are case-sensitive (K is not k): rebuild with the ordinal comparer.
            foreach (var cell in panel.Cells)
                cell.Antigens = new Dictionary<string, string>(cell.Antigens ?? new(), StringComparer.Ordinal);
            return panel;
        }

        public static List<ProficiencyGradeRow> ParseGrades(string? json) =>
            string.IsNullOrWhiteSpace(json) ? new() : JsonSerializer.Deserialize<List<ProficiencyGradeRow>>(json, Json) ?? new();

        /// <summary>A snapshot of a laboratory panel's typings (the cells the survey specimen was tested with).</summary>
        public static ProficiencyPanel Snapshot(Panel panel, IEnumerable<PanelCell> cells)
        {
            ArgumentNullException.ThrowIfNull(panel);
            ArgumentNullException.ThrowIfNull(cells);
            return new ProficiencyPanel
            {
                Name = panel.Name,
                LotNumber = panel.LotNumber,
                Vendor = panel.Vendor,
                IncludeAc = panel.IncludeAc,
                Cells = cells.Select(c => new ProficiencyCell
                {
                    CellNumber = c.CellNumber,
                    Antigens = c.Antigens.Where(a => !string.IsNullOrWhiteSpace(a.Value))
                        .ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal),
                }).ToList(),
            };
        }

        /// <summary>Empty grade rows for every cell of the panel (and the autocontrol when the panel has one).</summary>
        public static List<ProficiencyGradeRow> BlankGrades(ProficiencyPanel panel)
        {
            ArgumentNullException.ThrowIfNull(panel);
            var rows = panel.Cells.Select(c => new ProficiencyGradeRow { CellNumber = c.CellNumber }).ToList();
            if (panel.IncludeAc && rows.All(r => r.CellNumber != "AC")) rows.Add(new ProficiencyGradeRow { CellNumber = "AC" });
            return rows;
        }

        /// <summary>Problems that stop a case from being saved: unknown grades, cells not on the panel.</summary>
        public static List<string> ValidateGrades(ProficiencyPanel panel, IEnumerable<ProficiencyGradeRow> grades)
        {
            ArgumentNullException.ThrowIfNull(panel);
            ArgumentNullException.ThrowIfNull(grades);
            var problems = new List<string>();
            var cells = panel.Cells.Select(c => c.CellNumber).Append("AC").ToHashSet(StringComparer.Ordinal);
            foreach (var row in grades)
            {
                if (!cells.Contains(row.CellNumber)) problems.Add($"Cell {row.CellNumber} is not on the panel.");
                foreach (var (phase, value) in new[] { ("IS", row.IS), ("37", row.C37), ("AHG", row.AHG), ("CC", row.CC) })
                    if (!string.IsNullOrWhiteSpace(value) && !ReactionGrade.All.Contains(ReactionGrade.Normalize(value), StringComparer.Ordinal))
                        problems.Add($"Cell {row.CellNumber} {phase}: '{value}' is not a reaction grade.");
            }
            return problems;
        }

        /// <summary>Normalizes the typed grades (as the Reactions grid does), leaving blanks blank.</summary>
        public static List<ProficiencyGradeRow> NormalizeGrades(IEnumerable<ProficiencyGradeRow> grades) =>
            grades.Select(r => new ProficiencyGradeRow
            {
                CellNumber = r.CellNumber,
                IS = Norm(r.IS), C37 = Norm(r.C37), AHG = Norm(r.AHG), CC = Norm(r.CC),
            }).ToList();

        private static string Norm(string? v) => string.IsNullOrWhiteSpace(v) ? string.Empty : ReactionGrade.Normalize(v);

        /// <summary>
        /// Analyzes the survey case on an in-memory database built from its panel snapshot and grades. Nothing
        /// is stored anywhere; the laboratory database is not touched. Returns null when no grade was entered.
        /// </summary>
        public static AnalysisResult? Analyze(ProficiencySurveyCase survey)
        {
            ArgumentNullException.ThrowIfNull(survey);
            var panel = ParsePanel(survey.PanelJson);
            var grades = ParseGrades(survey.GradesJson).Where(g => g.HasAnyGrade).ToList();
            if (panel.Cells.Count == 0 || grades.Count == 0) return null;
            using var db = new DatabaseService(":memory:", new SessionContext(), AppSettings.Instance);
            var panelId = db.AddPanel(string.IsNullOrWhiteSpace(panel.Name) ? "Survey panel" : panel.Name, panel.LotNumber, panel.Vendor,
                panel.Cells.Count, null, panel.IncludeAc);
            db.ReplacePanelCells(panelId, panel.Cells.Select(c =>
            {
                var cell = new PanelCell { PanelId = panelId, CellNumber = c.CellNumber };
                foreach (var (antigen, value) in c.Antigens) cell.SetAntigen(antigen, value);
                return cell;
            }).ToList());
            const string specimen = "SURVEY";
            db.AddSpecimen(specimen, "plasma", null);
            db.LinkSpecimenPanel(specimen, panelId);
            foreach (var g in grades)
                db.SaveReaction(specimen, panelId, g.CellNumber, Blank(g.IS), Blank(g.C37), Blank(g.AHG), Blank(g.CC));
            return new AntibodyAnalyzer(db).AnalyzeSpecimen(specimen, updateDb: false);
        }

        private static string Blank(string v) => string.IsNullOrWhiteSpace(v) ? "NT" : v;

        /// <summary>The analysis as evidence text for the technologist (not an answer).</summary>
        public static string DescribeEvidence(AnalysisResult? result)
        {
            if (result == null) return "Enter grades to see the analysis.";
            var sb = new StringBuilder("Analysis of the survey grades (evidence for the technologist, not the answer; it is not recorded):\r\n");
            var suspected = result.Suspected.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(6).ToList();
            sb.AppendLine(suspected.Count == 0 ? "No antibody specificity suspected." :
                "Suspected: " + string.Join(", ", suspected.Select(s => $"{s.Key} ({s.Value.ToString("0.00", CultureInfo.InvariantCulture)}" +
                    (result.SuspectedStatistics.TryGetValue(s.Key, out var st) && st.MeetsIdentificationRule
                        ? ", meets " + AppSettings.Current.IdentificationRuleLabel : "") + ")")));
            if (result.RuledOut.Count > 0)
                sb.AppendLine("Ruled out: " + string.Join(", ", result.RuledOut.Keys.OrderBy(k => k, StringComparer.Ordinal).Take(30)));
            return sb.ToString().TrimEnd();
        }

        /// <summary>The antibodies of an answer, as normalized keys ("anti-K"); an empty list for "none".</summary>
        public static IReadOnlyList<string> AnswerKeys(string? answer)
        {
            var text = (answer ?? string.Empty).Trim();
            if (text.Length == 0 || NoneWords.Contains(text.TrimEnd('.'), StringComparer.OrdinalIgnoreCase)) return Array.Empty<string>();
            return FinalAntibodyParser.Split(text)
                .Select(a => PatientHistory.AntibodyKey(a) ?? a.Trim())
                .Distinct(StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// Compares the laboratory's answer with the graded answer, antibody by antibody, with the antigen's case
        /// (anti-K is not anti-k). "None" and "negative" mean no antibody.
        /// </summary>
        public static ProficiencyComparison Compare(string? labAnswer, string? gradedAnswer)
        {
            var reported = AnswerKeys(labAnswer);
            var expected = AnswerKeys(gradedAnswer);
            var missed = expected.Where(e => !reported.Contains(e, StringComparer.Ordinal)).ToList();
            var extra = reported.Where(r => !expected.Contains(r, StringComparer.Ordinal)).ToList();
            return new ProficiencyComparison(missed.Count == 0 && extra.Count == 0, expected, reported, missed, extra);
        }

        /// <summary>Graded cases per technologist: overall, then per year, newest year first.</summary>
        public static List<ProficiencyTrendRow> Trend(IEnumerable<ProficiencySurveyCase> cases)
        {
            var graded = cases.Where(c => c.IsGraded).ToList();
            var rows = new List<ProficiencyTrendRow>();
            foreach (var tech in graded.GroupBy(c => c.Technologist, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                rows.Add(Row(tech.Key, "All", tech.ToList()));
                foreach (var year in tech.GroupBy(c => (c.GradedAt ?? "").Length >= 4 ? c.GradedAt![..4] : "?").OrderByDescending(g => g.Key, StringComparer.Ordinal))
                    rows.Add(Row(tech.Key, year.Key, year.ToList()));
            }
            return rows;
        }

        private static ProficiencyTrendRow Row(string tech, string period, List<ProficiencySurveyCase> cases) => new(
            tech, period, cases.Count,
            cases.Count(c => c.ProviderGrade == ProficiencyGrade.Acceptable),
            cases.Count(c => Compare(c.LabAnswer, c.GradedAnswer).Agrees),
            cases.Select(c => c.GradedAt ?? "").Max(StringComparer.Ordinal) ?? "");

        /// <summary>The survey history as CSV (invariant culture) for the laboratory's proficiency-testing file.</summary>
        public static string ToCsv(IEnumerable<ProficiencySurveyCase> cases)
        {
            static string Q(string? v) => "\"" + (v ?? string.Empty).Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
            var sb = new StringBuilder("program,survey,specimen,received,technologist,lab_answer,answered_by,answered_at,graded_answer,provider_grade,agreement,graded_at\r\n");
            foreach (var c in cases)
                sb.AppendJoin(',', Q(c.Program), Q(c.SurveyId), Q(c.SpecimenId), Q(c.ReceivedDate), Q(c.Technologist), Q(c.LabAnswer),
                        Q(c.AnsweredBy), Q(c.AnsweredAt), Q(c.GradedAnswer), Q(c.ProviderGradeDisplay), Q(c.Agreement), Q(c.GradedAt))
                  .Append("\r\n");
            return sb.ToString();
        }
    }
}

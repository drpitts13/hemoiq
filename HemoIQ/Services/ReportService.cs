using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CsvHelper;
using CsvHelper.Configuration;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    public enum ReportType
    {
        SpecimenSummary,
        PanelSummary,
        AnalysisResults,
        AllSpecimens,
        AllPanels,
        ClinicalIdentification,
        PanelAntigram,
        PendingWork,
        /// <summary>Blank grid for manual grading at the bench, matching the panel layout (round 2 #17).</summary>
        BenchWorksheet
    }

    public class ReportService
    {
        /// <summary>Reasoning lines (round 3 #29) printed on the clinical report; the rest are on the Explain tab.</summary>
        public const int MaxReasoningLines = 15;

        private readonly DatabaseService _db;

        private readonly ISettingsProvider _settings;

        /// <param name="settings">Lab settings for report headers and review rules; the database's settings when null.</param>
        public ReportService(DatabaseService db, ISettingsProvider? settings = null)
        {
            _db = db;
            _settings = settings ?? db.Settings;
        }

        // ── Settings snapshot (one copy per report) ───────────────────────────

        /// <summary>The settings copies one report operation reads: its own, and those its analyses use.</summary>
        private sealed record OperationSettings(LabSettings Report, LabSettings Analysis);

        /// <summary>
        /// The copies taken when the current report operation started, per async flow (the service is
        /// shared, and two reports can be built at once); null outside an operation.
        /// </summary>
        private readonly AsyncLocal<OperationSettings?> _operation = new();

        /// <summary>The settings this report reads: the operation's copy, or the live ones outside an operation.</summary>
        private LabSettings ReportSettings => _operation.Value?.Report ?? _settings.Current;

        /// <summary>The settings the report's analyses use, or null (the workstation's current ones) outside an operation.</summary>
        private LabSettings? AnalysisSettings => _operation.Value?.Analysis;

        /// <summary>
        /// Runs one report operation on copies of the settings taken at its start, so a Preferences save
        /// part-way through a report cannot give it a header, analysis and audit entry under different
        /// values. Nested calls (a PDF export that builds the text) reuse the outer copies. The analyses
        /// use the analyzer's settings source (the workstation's settings); when that is the same object
        /// as this service's, both read the one copy.
        /// </summary>
        private T WithSettingsSnapshot<T>(Func<T> body)
        {
            if (_operation.Value != null) return body();
            var report = _settings.Current;
            var shared = AppSettings.Current;
            var reportCopy = report.Clone();
            _operation.Value = new OperationSettings(reportCopy, ReferenceEquals(report, shared) ? reportCopy : shared.Clone());
            try
            {
                return body();
            }
            finally
            {
                _operation.Value = null;
            }
        }

        private void WithSettingsSnapshot(Action body) => WithSettingsSnapshot(() => { body(); return true; });

        // ── Text preview ──────────────────────────────────────────────────────

        public string GeneratePreviewText(ReportType type, string? specimenId = null, int? panelId = null) =>
            WithSettingsSnapshot(() => GeneratePreviewTextCore(type, specimenId, panelId));

        private string GeneratePreviewTextCore(ReportType type, string? specimenId, int? panelId)
        {
            var body = type switch
            {
                ReportType.SpecimenSummary => SpecimenSummaryText(specimenId),
                ReportType.PanelSummary => PanelSummaryText(panelId),
                ReportType.AnalysisResults => AnalysisResultsText(specimenId),
                ReportType.AllSpecimens => AllSpecimensText(),
                ReportType.AllPanels => AllPanelsText(),
                ReportType.ClinicalIdentification => ClinicalIdentificationText(specimenId),
                ReportType.PanelAntigram => PanelAntigramText(panelId),
                ReportType.PendingWork => PendingWorkText(),
                ReportType.BenchWorksheet => BenchWorksheetText(specimenId, panelId),
                _ => string.Empty
            };
            var training = _db.IsTrainingDatabase
                ? "*** TRAINING MODE: not patient data. Known-answer training case; not for clinical use. ***" + Environment.NewLine + Environment.NewLine
                : string.Empty;
            return training + SoftwareIdentity.ReportPreamble() + body;
        }

        /// <summary>The patient's titer history and, for a prenatal specimen, the HDFN assessment.</summary>
        private void AppendTitersAndPrenatal(StringBuilder sb, Specimen s)
        {
            var settings = ReportSettings;
            var history = TiterHistory.ForPatient(_db, s, CriticalTiterTable.From(settings.CriticalTiters));
            if (history.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("TITER HISTORY (all of the patient's specimens; decision support)");
                sb.AppendLine(new string('-', 40));
                foreach (var t in history)
                {
                    var flag = t.IsFlagged ? "  " + t.Flag : string.Empty;
                    var score = t.Score is int sc ? $" score {sc}" : string.Empty;
                    sb.AppendLine($"  {t.CollectionDate}  {t.Accession,-12} {t.Antibody,-8} {t.Method,-14} {t.TiterDisplay}{score}{flag}");
                }
                if (TiterHistory.Banner(history, s.AccessionNumber) is string banner)
                    sb.AppendLine("  " + banner);
            }
            var prenatal = PrenatalAssessment.ReportSection(_db, s, settings);
            if (prenatal.Length > 0)
            {
                sb.AppendLine();
                sb.Append(prenatal);
            }
        }

        private void AppendPatientRecord(StringBuilder sb, Specimen s)
        {
            if (string.IsNullOrWhiteSpace(s.Mrn)) return;
            var p = _db.GetPatient(s.Mrn);
            if (p == null)
            {
                sb.AppendLine($"Patient: no patient record for MRN {s.Mrn}");
                return;
            }
            sb.AppendLine($"Patient: {p.Display}");
            sb.AppendLine($"Antigen-negative units: {AntigenNegativeRequirement.Display(p.AntigenNegative)}");
            sb.AppendLine($"Transfusion requirements: {p.TransfusionRequirements ?? "None recorded"}");
            sb.AppendLine($"HPC transplant: {TransplantDisplay.Text(p)}");
            if (!string.IsNullOrWhiteSpace(p.BloodBankComments))
                sb.AppendLine($"Blood bank comments: {p.BloodBankComments}");
        }

        /// <summary>
        /// Round 2 #11-20: antibody history card, transfusion requirements, medications and RhIG, specimen
        /// age, warm-autoantibody plan and aliquots, eluate interpretation, critical calls and grid review.
        /// </summary>
        private void AppendClinicalWorkup(StringBuilder sb, Specimen s)
        {
            var lines = ClinicalWorkupSummary.Lines(_db, s, ReportSettings, DateTime.Now);
            sb.AppendLine("CLINICAL WORKUP AND TRANSFUSION REQUIREMENTS (decision support, not a diagnosis or an order)");
            sb.AppendLine(new string('-', 40));
            foreach (var line in lines) sb.AppendLine("  " + line);
            sb.AppendLine();
        }

        /// <summary>
        /// Round 2 #17: a printable bench worksheet for manual grading. Each linked panel (or the selected
        /// one) is printed with its antigen typing and blank IS / 37 / AHG / CC (and configured extra phase)
        /// cells, plus an autocontrol row and signature lines. Grades are transcribed into HemoIQ afterwards.
        /// </summary>
        private string BenchWorksheetText(string? specimenId, int? panelId)
        {
            if (specimenId == null) return "No specimen selected.";
            var s = _db.GetSpecimen(specimenId);
            if (s == null) return $"Specimen {specimenId} not found.";
            var settings = ReportSettings;
            var linked = _db.GetSpecimenPanels(specimenId);
            var panels = panelId is int pid && linked.Any(p => p.PanelId == pid)
                ? linked.Where(p => p.PanelId == pid).ToList()
                : linked;
            var sb = new StringBuilder();
            sb.AppendLine(settings.LabName.ToUpperInvariant());
            sb.AppendLine("BENCH WORKSHEET: manual grading (transcribe the grades into HemoIQ; this sheet is not a result)");
            sb.AppendLine(new string('=', 78));
            sb.AppendLine($"Accession: {s.AccessionNumber,-16} Type: {s.Type,-8} MRN: {s.Mrn ?? "not recorded"}");
            sb.AppendLine($"Collected: {s.CollectedAt ?? "not recorded"}   Printed: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}");
            if (panels.Count == 0)
            {
                sb.AppendLine();
                sb.AppendLine("No panel is linked to this specimen. Attach a panel on the Specimens tab, then print the worksheet.");
                return sb.ToString();
            }
            var phases = new List<string> { "IS", "37", "AHG", "CC" };
            phases.AddRange(ExtraPhaseParser.Parse(settings.ExtraPhases).Where(p => !ExtraPhaseParser.IsDilution(p)));
            foreach (var panel in panels)
            {
                var cells = _db.GetPanelCells(panel.PanelId);
                var antigens = PanelCell.AntigensTypedOnAnyCell(_db.GetPanelDisplayAntigens(panel.PanelId), cells);
                sb.AppendLine();
                sb.AppendLine($"Panel: {panel.Name}   Lot: {panel.LotNumber ?? "N/A"}   Vendor: {panel.Vendor ?? "N/A"}   Expires: {panel.ExpirationDate ?? "N/A"}");
                sb.AppendLine("Run / treatment: ____________________   Method: ____________________");
                sb.Append($"{"Cell",-5}");
                foreach (var ag in antigens) sb.Append(ag.PadLeft(Math.Max(3, ag.Length) + 1));
                sb.Append(" |");
                foreach (var ph in phases) sb.Append($" {ph,-5}");
                sb.AppendLine();
                var width = 5 + antigens.Sum(a => Math.Max(3, a.Length) + 1) + 2 + phases.Count * 6;
                sb.AppendLine(new string('-', width));
                foreach (var cell in cells.Where(c => !string.Equals(c.CellNumber, "AC", StringComparison.OrdinalIgnoreCase)))
                {
                    sb.Append($"{cell.CellNumber,-5}");
                    foreach (var ag in antigens) sb.Append(cell.PrintedAntigen(ag).PadLeft(Math.Max(3, ag.Length) + 1));
                    sb.Append(" |");
                    foreach (var _ in phases) sb.Append(" _____");
                    sb.AppendLine();
                }
                sb.Append($"{"AC",-5}{new string(' ', antigens.Sum(a => Math.Max(3, a.Length) + 1))} |");
                foreach (var _ in phases) sb.Append(" _____");
                sb.AppendLine();
                AppendOmittedAntigenNote(sb, _db.GetPanelDisplayAntigens(panel.PanelId).Count, antigens.Count);
            }
            sb.AppendLine();
            sb.AppendLine("Grades: 0, w+, 1+, 2+, 3+, 4+, MF, H, NT. Check cells (CC) on every nonreactive AHG tube.");
            sb.AppendLine("Read by: ____________________  Date/time: ______________   Entered into HemoIQ by: ____________________");
            sb.AppendLine("Second reader (if required): ____________________  Date/time: ______________");
            return sb.ToString();
        }

        private void AppendPatientHistory(StringBuilder sb, Specimen s)
        {
            AppendPatientRecord(sb, s);
            AppendClinicalWorkup(sb, s);
            if (string.IsNullOrWhiteSpace(s.Mrn)) return;
            var lines = PatientHistory.Describe(PatientHistory.OtherSpecimens(_db, s));
            sb.AppendLine($"Patient history (other specimens, MRN {s.Mrn}):");
            if (lines.Count == 0) sb.AppendLine("  None recorded.");
            foreach (var line in lines) sb.AppendLine($"  {line}");
        }

        private string SpecimenSummaryText(string? specimenId)
        {
            if (specimenId == null) return "No specimen selected.";
            var s = _db.GetSpecimen(specimenId);
            if (s == null) return $"Specimen {specimenId} not found.";
            var sb = new StringBuilder();
            sb.AppendLine($"SPECIMEN SUMMARY — {s.AccessionNumber}");
            sb.AppendLine(new string('=', 50));
            sb.AppendLine($"MRN:             {s.Mrn ?? "Not recorded"}");
            sb.AppendLine($"Type:            {s.Type}");
            sb.AppendLine($"Created:         {s.CreatedDate}");
            sb.AppendLine($"Expiration:      {s.ExpirationDate ?? "N/A"}");
            sb.AppendLine($"Last Analyzed:   {s.LastAnalyzedAt ?? "Never"}");
            if (!string.IsNullOrWhiteSpace(s.Phenotype))
                sb.AppendLine($"Phenotype:       {s.Phenotype}");
            if (!string.IsNullOrWhiteSpace(s.Genotype))
                sb.AppendLine($"Genotype:        {s.Genotype}");
            if (!string.IsNullOrWhiteSpace(s.PreviousAntibodies))
                sb.AppendLine($"Previous Abs:    {s.PreviousAntibodies}");
            sb.AppendLine($"Transfusion:     {s.TransfusionDisplay}");
            if (s.Dat.AnyRecorded)
                sb.AppendLine($"DAT:             {s.DatDisplay}");
            if (!string.IsNullOrWhiteSpace(s.Notes))
                sb.AppendLine($"Notes:           {s.Notes}");
            AppendPatientHistory(sb, s);
            sb.AppendLine();

            var panels = _db.GetSpecimenPanels(specimenId);
            sb.AppendLine($"LINKED PANELS ({panels.Count}):");
            foreach (var p in panels) sb.AppendLine($"  {p.Name} (Lot: {p.LotNumber ?? "N/A"})");
            sb.AppendLine();

            AppendCurrentSuspectedAndRuleouts(sb, specimenId);
            AppendTitersAndPrenatal(sb, s);
            return sb.ToString();
        }

        private string PanelSummaryText(int? panelId)
        {
            if (panelId == null) return "No panel selected.";
            var p = _db.GetPanel(panelId.Value);
            if (p == null) return "Panel not found.";
            var sb = new StringBuilder();
            sb.AppendLine($"PANEL SUMMARY — {p.Name}");
            sb.AppendLine(new string('=', 50));
            sb.AppendLine($"Lot:        {p.LotNumber ?? "N/A"}");
            sb.AppendLine($"Vendor:     {p.Vendor ?? "N/A"}");
            sb.AppendLine($"Cells:      {p.NumCells}{(p.IncludeAc ? " + AC" : "")}");
            sb.AppendLine($"Expiration: {p.ExpirationDate ?? "N/A"}");
            var cells = _db.GetPanelCells(panelId.Value);
            AppendPanelDataQuality(sb, p, cells);
            sb.AppendLine();
            AppendAntigenGrid(sb, panelId.Value, cells);
            return sb.ToString();
        }

        /// <summary>Typing completeness and lot findings, the same checks the Worklist uses.</summary>
        private void AppendPanelDataQuality(StringBuilder sb, Panel p, List<PanelCell> cells)
        {
            var summary = PanelIntegrityCheck.Summarize(cells);
            sb.AppendLine($"Typing:     {summary.Display}");
            var findings = new List<string>();
            if (summary.Untyped.Count > 0)
                findings.Add(PanelIntegrityCheck.DescribeUntyped(p, summary.Untyped, summary.Cells));
            if (summary.Partial.Count > 0)
                findings.Add($"Typed on some cells but NT on others: {string.Join(", ", summary.Partial)}. " +
                             "Check these columns against the vendor antigram.");
            var dupes = PanelIntegrityCheck.DuplicatesOf(_db.GetAllPanels(), p.Vendor, p.LotNumber, p.PanelId);
            if (dupes.Count > 0)
                findings.Add($"Lot also stored as {PanelIntegrityCheck.DescribeDuplicates(dupes)}.");
            if (findings.Count == 0) return;
            sb.AppendLine("Data quality (review before use):");
            foreach (var f in findings) sb.AppendLine($"  • {f}");
        }

        private string PanelAntigramText(int? panelId)
        {
            if (panelId == null) return "No panel selected.";
            var p = _db.GetPanel(panelId.Value);
            if (p == null) return "Panel not found.";
            var sb = new StringBuilder();
            var lab = ReportSettings.LabName;
            sb.AppendLine(lab.ToUpperInvariant());
            sb.AppendLine("PANEL ANTIGRAM");
            sb.AppendLine($"{p.Name}   Lot: {p.LotNumber ?? "N/A"}   Vendor: {p.Vendor ?? "N/A"}   Exp: {p.ExpirationDate ?? "N/A"}");
            sb.AppendLine(new string('=', 78));
            AppendAntigenGrid(sb, panelId.Value, _db.GetPanelCells(panelId.Value));
            return sb.ToString();
        }

        private void AppendAntigenGrid(StringBuilder sb, int panelId, IReadOnlyList<PanelCell> cells)
        {
            var fullOrder = _db.GetPanelDisplayAntigens(panelId);
            var headerAntigens = PanelCell.AntigensTypedOnAnyCell(fullOrder, cells);
            sb.Append($"{"Cell",-6}");
            foreach (var ag in headerAntigens) sb.Append($" {ag,4}");
            sb.AppendLine();
            sb.AppendLine(new string('-', 6 + headerAntigens.Count * 5));
            foreach (var cell in cells)
            {
                sb.Append($"{cell.CellNumber,-6}");
                foreach (var ag in headerAntigens) sb.Append($" {cell.PrintedAntigen(ag),4}");
                sb.AppendLine();
            }
            AppendOmittedAntigenNote(sb, fullOrder.Count, headerAntigens.Count);
        }

        private static void AppendOmittedAntigenNote(StringBuilder sb, int fullCount, int printedCount)
        {
            if (printedCount < fullCount)
                sb.AppendLine("Antigens that are NT on every cell are omitted.");
        }

        private string AnalysisResultsText(string? specimenId)
        {
            if (specimenId == null) return "No specimen selected.";
            var runs = _db.GetAllSpecimenRuns(specimenId);
            var sb = new StringBuilder();
            sb.AppendLine($"ANALYSIS RESULTS — {specimenId}");
            sb.AppendLine(new string('=', 50));
            sb.AppendLine(AnalysisTraceLine(specimenId));
            var result = TryAnalyze(specimenId);
            if (result == null)
            {
                AppendSavedSuspectedAndRuleouts(sb, specimenId);
            }
            else
            {
                AppendSuspectedAndRuleouts(sb, result);
                var pattern = SpecimenPatternEvidence.Format(result);
                if (!string.IsNullOrWhiteSpace(pattern))
                {
                    sb.AppendLine();
                    sb.AppendLine("PATTERN EVIDENCE (not a diagnosis):");
                    sb.AppendLine(pattern);
                }
            }

            if (runs.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine($"PANEL RUNS ({runs.Count}):");
                foreach (var run in runs)
                    sb.AppendLine($"  [{run.PanelName}] {run.DisplayLabel}");
            }
            return sb.ToString();
        }

        private void AppendAmendmentHistory(StringBuilder sb, IReadOnlyList<AmendmentEntry> amendments, string accession)
        {
            if (amendments.Count == 0) return;
            sb.AppendLine("  Amendment history (earlier identifications, cleared with a reason):");
            foreach (var line in AmendmentHistory.Lines(amendments))
                sb.AppendLine(line);
            var superseded = AmendmentHistory.SupersededReports(_db, accession);
            if (superseded.Count == 0) return;
            sb.AppendLine($"  Superseded reports ({superseded.Count}): issued before the identification was cleared. " +
                          "Recall these copies or mark them superseded, and notify each recipient:");
            foreach (var line in AmendmentHistory.SupersededLines(superseded))
                sb.AppendLine(line);
        }

        /// <summary>Everything the Clinical Identification sections read, computed once.</summary>
        private sealed record ClinicalReportContext(
            Specimen Specimen,
            AntibodyAnalyzer Analyzer,
            AnalysisResult Analysis,
            List<PanelRun> Runs,
            IReadOnlyList<AmendmentEntry> Amendments);

        private string ClinicalIdentificationText(string? specimenId)
        {
            if (specimenId == null) return "No specimen selected.";
            var s = _db.GetSpecimen(specimenId);
            if (s == null) return $"Specimen {specimenId} not found.";

            var settings = ReportSettings;
            var analyzer = new AntibodyAnalyzer(_db);
            var ctx = new ClinicalReportContext(s, analyzer, analyzer.AnalyzeSpecimen(specimenId, updateDb: false, AnalysisSettings),
                _db.GetAllSpecimenRuns(specimenId), AmendmentHistory.For(_db, specimenId));
            var sb = new StringBuilder();

            // Fixed header (not a template section): the lab's letterhead, the report title, the
            // amendment status and the software and report-layout versions are always printed.
            sb.AppendLine(settings.LabName.ToUpperInvariant());
            foreach (var line in ReportTemplate.HeaderLines(settings))
                sb.AppendLine(line);
            sb.AppendLine("ANTIBODY IDENTIFICATION WORKSHEET");
            sb.AppendLine(new string('=', 78));
            if (AmendmentHistory.Banner(s.HasFinalCall, ctx.Amendments) is string banner)
                sb.AppendLine(banner);
            sb.AppendLine(AnalysisTraceLine(specimenId));
            sb.AppendLine($"Report layout {ReportTemplate.Version(settings)}");

            foreach (var section in ReportTemplate.PrintedSections(settings))
            {
                switch (section)
                {
                    case ReportSection.Patient: AppendPatientSection(sb, s); break;
                    case ReportSection.Specimen: AppendSpecimenSection(sb, s); break;
                    case ReportSection.Comments: AppendCommentsSection(sb, s); break;
                    case ReportSection.Panels: AppendPanelsSection(sb, ctx); break;
                    case ReportSection.Reactions: AppendReactionsSection(sb, ctx); break;
                    case ReportSection.FinalIdentification: AppendFinalIdentificationSection(sb, ctx); break;
                    case ReportSection.Analysis: AppendAnalysisSection(sb, ctx); break;
                    case ReportSection.History: AppendHistorySection(sb, ctx); break;
                    case ReportSection.Signatures: AppendSignatureSection(sb); break;
                }
            }

            var footer = ReportTemplate.FooterLines(settings);
            if (footer.Count > 0)
            {
                sb.AppendLine();
                foreach (var line in footer)
                    sb.AppendLine(line);
            }
            return sb.ToString();
        }

        private void AppendPatientSection(StringBuilder sb, Specimen s)
        {
            sb.AppendLine($"Accession: {s.AccessionNumber,-16} Type: {s.Type,-10} Date: {DateTime.Now:yyyy-MM-dd}");
            sb.AppendLine($"MRN: {s.Mrn ?? "Not recorded"}");
            AppendPatientRecord(sb, s);
            sb.AppendLine();
        }

        private void AppendSpecimenSection(StringBuilder sb, Specimen s)
        {
            sb.AppendLine($"Investigation status: {InvestigationStatusService.Compute(_db, s).Summary}");
            sb.AppendLine($"Collected: {s.CollectedAt ?? "not recorded"}   Received: {s.ReceivedAt ?? s.CreatedDate}   Expires: {s.ExpirationDate ?? "N/A"}");
            sb.AppendLine($"Origin: {(s.OriginDisplay.Length == 0 ? "not recorded" : s.OriginDisplay)}");
            sb.AppendLine($"Receipt checklist: {ReceiptChecklist.Summary(ReceiptChecklist.Evaluate(_db, s))}");
            sb.AppendLine($"Phenotype: {s.Phenotype ?? "N/A"}");
            sb.AppendLine($"Genotype: {s.Genotype ?? "N/A"}");
            sb.AppendLine($"Previous antibodies: {s.PreviousAntibodies ?? "N/A"}");
            sb.AppendLine($"Transfusion: {s.TransfusionDisplay}");
            sb.AppendLine($"Pregnancy: {s.PregnancyDisplay}");
            sb.AppendLine($"DAT: {s.DatDisplay}");
            sb.AppendLine($"Visual hemolysis: {SpecimenHemolysis.Label(s.Hemolysis)}");
            sb.AppendLine();
        }

        private static void AppendCommentsSection(StringBuilder sb, Specimen s)
        {
            if (string.IsNullOrWhiteSpace(s.Notes)) return;
            sb.AppendLine($"Notes: {s.Notes}");
            sb.AppendLine();
        }

        private void AppendPanelsSection(StringBuilder sb, ClinicalReportContext ctx)
        {
            if (ctx.Runs.Count == 0) return;
            sb.AppendLine($"PANELS USED ({ctx.Runs.Select(r => r.PanelId).Distinct().Count()})");
            foreach (var group in ctx.Runs.GroupBy(r => r.PanelId))
            {
                var panel = _db.GetPanel(group.Key);
                sb.AppendLine($"  {panel?.Name ?? group.First().PanelName}   Lot: {panel?.LotNumber ?? "N/A"}   " +
                              $"Vendor: {panel?.Vendor ?? "N/A"}   Expires: {panel?.ExpirationDate ?? "N/A"}   Runs: {group.Count()}");
            }
            sb.AppendLine();
        }

        private void AppendReactionsSection(StringBuilder sb, ClinicalReportContext ctx)
        {
            foreach (var run in ctx.Runs)
            {
                var panel = _db.GetPanel(run.PanelId);
                var cells = _db.GetPanelCells(run.PanelId);
                var rxns = _db.GetReactions(run.RunId).ToDictionary(r => r.CellNumber);
                sb.AppendLine($"Panel: {panel?.Name ?? run.PanelName}   Lot: {panel?.LotNumber ?? "N/A"}   Vendor: {panel?.Vendor ?? "N/A"}");
                sb.AppendLine($"Run: {run.DisplayLabel}");

                var fullOrder = _db.GetPanelDisplayAntigens(run.PanelId);
                var antigens = PanelCell.AntigensTypedOnAnyCell(fullOrder, cells);
                sb.Append($"{"Cell",-5}");
                foreach (var ag in antigens)
                    sb.Append(ag.PadLeft(Math.Max(3, ag.Length) + 1));
                sb.Append("  IS   37   AHG  CC");
                sb.AppendLine();
                sb.AppendLine(new string('-', 5 + antigens.Sum(a => Math.Max(3, a.Length) + 1) + 22));

                foreach (var cell in cells)
                {
                    rxns.TryGetValue(cell.CellNumber, out var rxn);
                    sb.Append($"{cell.CellNumber,-5}");
                    foreach (var ag in antigens)
                    {
                        var w = Math.Max(3, ag.Length) + 1;
                        var v = cell.PrintedAntigen(ag);
                        sb.Append(v.PadLeft(w));
                    }
                    sb.Append($"  {(rxn?.IS ?? "NT"),-4} {(rxn?.C37 ?? "NT"),-4} {(rxn?.AHG ?? "NT"),-4} {rxn?.CC ?? "NT"}");
                    sb.AppendLine();
                }
                AppendOmittedAntigenNote(sb, fullOrder.Count, antigens.Count);
                sb.AppendLine();
            }
        }

        /// <summary>Required: the confirmed identification, who confirmed and reviewed it, and the amendment history.</summary>
        private void AppendFinalIdentificationSection(StringBuilder sb, ClinicalReportContext ctx)
        {
            var s = ctx.Specimen;
            sb.AppendLine("INTERPRETATION");
            sb.AppendLine(new string('-', 40));
            if (s.HasFinalCall)
            {
                sb.AppendLine("FINAL IDENTIFICATION (confirmed)");
                sb.AppendLine($"  {s.FinalAntibodies}");
                sb.AppendLine($"  Confirmed by {s.IdentifiedBy ?? "—"} on {s.IdentifiedAt ?? "—"}");
                foreach (var o in ConfirmationOverrides.ForCurrentConfirmation(_db, s.AccessionNumber))
                    sb.AppendLine($"  Warning overridden at confirmation: {o}");
                if (s.IsReviewed)
                    sb.AppendLine($"  Supervisor reviewed by {s.ReviewedBy} on {s.ReviewedAt ?? "—"}");
                else if (ReportSettings.RequireSupervisorReview)
                    sb.AppendLine("  Supervisor review: PENDING");
                if (!string.IsNullOrWhiteSpace(s.FinalComment))
                    sb.AppendLine($"  Comment: {s.FinalComment}");
                AppendSignatures(sb, s.AccessionNumber);
                AppendAmendmentHistory(sb, ctx.Amendments, s.AccessionNumber);
            }
            else
            {
                sb.AppendLine("FINAL IDENTIFICATION: not confirmed. The suggestions below are decision support for review by trained staff.");
                AppendAmendmentHistory(sb, ctx.Amendments, s.AccessionNumber);
            }
            sb.AppendLine();
        }

        /// <summary>The electronic signatures in force on the identification (#25, 21 CFR 11.50).</summary>
        private void AppendSignatures(StringBuilder sb, string accession)
        {
            var valid = _db.GetSignatures("specimen", accession).Where(g => g.IsValid).ToList();
            if (valid.Count == 0) return;
            sb.AppendLine("  Electronic signatures:");
            foreach (var g in valid)
                sb.AppendLine($"    {g.Manifestation}");
        }

        private void AppendAnalysisSection(StringBuilder sb, ClinicalReportContext ctx)
        {
            var s = ctx.Specimen;
            var analysis = ctx.Analysis;
            // Round 3 #31: the identification rule in force, and who overrode it for this analysis and why.
            var ruleLine = IdentificationRuleOverrides.Banner(analysis);
            if (ruleLine.Length > 0)
                sb.AppendLine(ruleLine);
            if (s.HasFinalCall)
            {
                sb.AppendLine("Analyzer suspected (for reference):");
                if (analysis.Suspected.Count > 0)
                {
                    foreach (var (ab, prob) in analysis.Suspected.OrderByDescending(x => x.Value))
                        sb.AppendLine(FormatSuspectedAntibodyLine(ab, prob, analysis));
                }
                else
                {
                    sb.AppendLine("  None.");
                }
            }
            else
            {
                if (analysis.Acs.Antigens.Count > 0 && (analysis.Acs.IsEligible || analysis.Acs.IsEligibleWithException))
                    sb.AppendLine("Clinically significant antibodies evaluated (lab-configured): " +
                                  string.Join(", ", analysis.Acs.Antigens.Select(ag => "anti-" + ag)) + ".");
                if (analysis.Acs.IsEligible)
                {
                    sb.AppendLine("All clinically significant antibodies are ruled out.");
                    sb.AppendLine($"Suggested result: {AntigenConstants.AcsResultText}");
                }
                else if (analysis.Acs.IsEligibleWithException)
                {
                    sb.AppendLine("All clinically significant antibodies are ruled out, with ≥95% exception.");
                    sb.AppendLine($"Suggested result: {analysis.Acs.SuggestedCombinedResult}");
                    if (!string.IsNullOrWhiteSpace(analysis.Acs.SuggestedComment))
                        sb.AppendLine($"Comment: {analysis.Acs.SuggestedComment}");
                }

                if (analysis.Suspected.Count > 0)
                {
                    sb.AppendLine("Suspected antibodies (unconfirmed):");
                    foreach (var (ab, prob) in analysis.Suspected.OrderByDescending(x => x.Value))
                        sb.AppendLine(FormatSuspectedAntibodyLine(ab, prob, analysis));
                }
                else if (!analysis.Acs.IsEligible && !analysis.Acs.IsEligibleWithException
                         && SpecimenPatternEvidence.PatternLines(analysis).Count == 0)
                {
                    sb.AppendLine("No antibodies suspected based on current reactions.");
                }
            }
            AppendPatternEvidence(sb, analysis);
            sb.AppendLine();
            if (analysis.RuleoutEvaluations.Count > 0)
            {
                var met = analysis.RuleoutEvaluations.Where(e => e.MeetsCriteria).ToList();
                var pending = analysis.RuleoutEvaluations.Where(e => !e.MeetsCriteria).ToList();
                if (met.Count > 0)
                {
                    sb.AppendLine("Ruled out (configured criteria met):");
                    foreach (var ev in met.OrderBy(e => e.Antibody))
                        sb.AppendLine($"  [{RuleoutStrengthText.Display(RuleoutStrengthText.Of(ev))}] " + ev.Explanation);
                }
                if (pending.Count > 0)
                {
                    sb.AppendLine("Rule-out in progress:");
                    foreach (var ev in pending.OrderBy(e => e.Antibody))
                        sb.AppendLine("  " + ev.Explanation);
                }
            }
            else if (analysis.RuledOut.Count > 0)
            {
                sb.AppendLine("Ruled out:");
                sb.AppendLine("  " + string.Join(", ", analysis.RuledOut.Keys.OrderBy(x => x)));
            }
            if (analysis.WeakReactivity?.IsWeak == true && !string.IsNullOrEmpty(analysis.WeakReactivity.Explanation))
                sb.AppendLine(analysis.WeakReactivity.Explanation);
            AppendReconsideredRuleouts(sb, analysis);
            // A confirmed call is checked as confirmed; otherwise the antibodies meeting the ID rule.
            var separation = s.HasFinalCall
                ? ctx.Analyzer.EvaluateFinalCall(s.AccessionNumber, s.FinalAntibodies, AnalysisSettings)
                : analysis.SeparationEvaluations;
            if (separation.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine(s.HasFinalCall
                    ? "Multiple-antibody separation for the confirmed call (suggested criterion, not a rule-out):"
                    : "Multiple-antibody separation (suggested criterion, not a rule-out):");
                foreach (var sep in separation)
                    sb.AppendLine($"  {RuleoutPolicy.DisplayAntibody(sep.Antibody)}: {sep.Display}" +
                                  (sep.MeetsCriterion ? "" : " — SHORT") + $". {sep.Explanation}");
            }
            if (analysis.AbsorptionConclusions.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Absorption comparison (evidence only, not a diagnosis):");
                foreach (var abs in analysis.AbsorptionConclusions)
                    sb.AppendLine("  " + abs.Explanation);
            }
            if (analysis.AdsorptionScoreExclusions.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Ordinary probability and pattern scores excluded these reactions:");
                foreach (var exclusion in analysis.AdsorptionScoreExclusions)
                    sb.AppendLine("  " + exclusion);
            }
            // Round 3 #29: one plain-language line per antibody, before the full narratives.
            var reasoning = analysis.CandidateExplanations.Where(e => !string.IsNullOrWhiteSpace(e.Reasoning)).ToList();
            if (reasoning.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Reasoning per antibody (evidence for review, not a diagnosis):");
                foreach (var exp in reasoning.Take(MaxReasoningLines))
                    sb.AppendLine("  • " + exp.Reasoning);
                if (reasoning.Count > MaxReasoningLines)
                    sb.AppendLine($"  … and {reasoning.Count - MaxReasoningLines} more on the Explain tab.");
            }
            if (analysis.CandidateExplanations.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Explain Analysis (decision support, not a diagnosis):");
                foreach (var exp in analysis.CandidateExplanations.Take(8))
                    sb.AppendLine("  " + exp.Narrative);
            }
            // Separation lines already printed above are not repeated.
            var printed = separation.Select(e => e.Explanation).ToHashSet(StringComparer.Ordinal);
            var suggestions = analysis.Suggestions.Where(x => !printed.Contains(x)).ToList();
            if (suggestions.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Suggestions:");
                foreach (var sug in suggestions)
                    sb.AppendLine($"  • {sug}");
            }

            AppendTitersAndPrenatal(sb, s);

            sb.AppendLine();
        }

        private void AppendHistorySection(StringBuilder sb, ClinicalReportContext ctx)
        {
            var s = ctx.Specimen;
            if (!string.IsNullOrWhiteSpace(s.Mrn))
            {
                var lines = PatientHistory.Describe(PatientHistory.OtherSpecimens(_db, s));
                sb.AppendLine($"Patient history (other specimens, MRN {s.Mrn}):");
                if (lines.Count == 0) sb.AppendLine("  None recorded.");
                foreach (var line in lines) sb.AppendLine($"  {line}");
                sb.AppendLine();
            }
            AppendClinicalWorkup(sb, s);
            sb.AppendLine("INVESTIGATION TIMELINE");
            sb.AppendLine(new string('-', 40));
            foreach (var e in InvestigationTimeline.Build(_db, s))
                sb.AppendLine($"  {e.Display}");
            sb.AppendLine();
        }

        private static void AppendSignatureSection(StringBuilder sb)
        {
            sb.AppendLine(new string('_', 78));
            sb.AppendLine("Technologist: ___________________________  Date: ______________");
            sb.AppendLine();
            sb.AppendLine("Supervisor:   ___________________________  Date: ______________");
        }

        private static void AppendPatternEvidence(StringBuilder sb, AnalysisResult analysis)
        {
            var lines = SpecimenPatternEvidence.PatternLines(analysis);
            if (lines.Count == 0) return;
            sb.AppendLine();
            sb.AppendLine("Pattern evidence (not a diagnosis):");
            foreach (var line in lines)
                sb.AppendLine("  " + line);
        }

        private void AppendCurrentSuspectedAndRuleouts(StringBuilder sb, string specimenId)
        {
            var result = TryAnalyze(specimenId);
            if (result == null)
            {
                AppendSavedSuspectedAndRuleouts(sb, specimenId);
                return;
            }
            AppendSuspectedAndRuleouts(sb, result);
        }

        private static void AppendSuspectedAndRuleouts(StringBuilder sb, AnalysisResult result)
        {
            var suspected = SpecimenPatternEvidence.SuspectedRows(result);
            var ruleLine = IdentificationRuleOverrides.Banner(result);
            if (ruleLine.Length > 0)
                sb.AppendLine(ruleLine);
            sb.AppendLine($"SUSPECTED ANTIBODIES ({suspected.Count}):");
            foreach (var a in suspected)
                sb.AppendLine($"  {a.Antibody}  {a.Probability * 100:F1}%");
            sb.AppendLine();
            var ruleouts = SpecimenPatternEvidence.RuleoutRows(result);
            sb.AppendLine($"RULED-OUT ANTIBODIES ({ruleouts.Count}):");
            foreach (var r in ruleouts)
                sb.AppendLine(FormatRuleoutCountLine(r));
        }

        private static string FormatRuleoutCountLine(SpecimenRuleout r)
        {
            var line = $"  {r.Antibody}  (x{r.RuleoutCount})";
            return string.IsNullOrWhiteSpace(r.Note) ? line : $"{line}  {r.Note}";
        }

        private void AppendSavedSuspectedAndRuleouts(StringBuilder sb, string specimenId)
        {
            var antibodies = _db.GetSpecimenAntibodies(specimenId);
            sb.AppendLine($"SUSPECTED ANTIBODIES ({antibodies.Count}):");
            foreach (var a in antibodies)
                sb.AppendLine($"  {a.Antibody}  {a.Probability * 100:F1}%");
            sb.AppendLine();
            var ruleouts = _db.GetSpecimenRuleouts(specimenId);
            sb.AppendLine($"RULED-OUT ANTIBODIES ({ruleouts.Count}):");
            foreach (var r in ruleouts)
                sb.AppendLine(FormatRuleoutCountLine(r));
        }

        private void WriteSpecimenSummaryCsv(CsvWriter csv, string specimenId)
        {
            var result = TryAnalyze(specimenId);
            var antibodies = result == null
                ? _db.GetSpecimenAntibodies(specimenId)
                : SpecimenPatternEvidence.SuspectedRows(result);
            var ruleouts = result == null
                ? _db.GetSpecimenRuleouts(specimenId)
                : SpecimenPatternEvidence.RuleoutRows(result);

            csv.WriteField("Antibodies");
            csv.NextRecord();
            csv.WriteRecords(antibodies.Select(a => new { a.Antibody, Score = $"{a.Probability * 100:F1}%" }));
            csv.WriteField("Ruleouts");
            csv.NextRecord();
            csv.WriteField("Antibody");
            csv.WriteField("RuleoutCount");
            csv.WriteField("CheckCell");
            csv.NextRecord();
            foreach (var r in ruleouts)
            {
                csv.WriteField(r.Antibody);
                csv.WriteField(r.RuleoutCount);
                csv.WriteField(r.Note);
                csv.NextRecord();
            }
        }

        private AnalysisResult? TryAnalyze(string specimenId)
        {
            try
            {
                return new AntibodyAnalyzer(_db).AnalyzeSpecimen(specimenId, updateDb: false, AnalysisSettings);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private string AnalysisTraceLine(string specimenId)
        {
            var settings = ReportSettings;
            var snap = _db.GetLatestAnalysisSnapshot(specimenId);
            var version = snap?.SoftwareVersion ?? SoftwareIdentity.Version;
            var settingsText = snap?.SettingsJson
                ?? $"threshold={settings.ProbabilityThreshold:0.00}; idRule={IdentificationRuleOverrides.RuleText(_db.EffectiveAnalysisSettings(specimenId, settings))}; acs={settings.AcsRuleoutCount}";
            var fingerprint = snap == null ? "n/a" : snap.InputFingerprint;
            var rules = snap?.RuleEngineVersion == null
                ? ""
                : $"  Rule engine v{snap.RuleEngineVersion}";
            var who = string.IsNullOrWhiteSpace(snap?.AnalyzedBy)
                ? ""
                : $"  Operator {snap!.AnalyzedBy}";
            var absorption = string.IsNullOrWhiteSpace(snap?.AbsorptionJson)
                ? ""
                : "  Absorption comparison stored";
            return $"Software {version}{rules}{who}{absorption}  Settings: {settingsText}  Input fingerprint: {fingerprint}";
        }

        /// <summary>
        /// Rule-outs the evidence questions (round 3 #1): the reason, the evidence and the retest
        /// recommendation for each, after the rule-out list.
        /// </summary>
        public static void AppendReconsideredRuleouts(StringBuilder sb, AnalysisResult analysis)
        {
            var list = analysis.ReconsideredRuleouts ?? new List<ReconsideredRuleout>();
            if (list.Count == 0) return;
            sb.AppendLine("Ruled out, but evidence suggests a false-negative rule-out (not identified; retest):");
            foreach (var r in list)
                sb.AppendLine($"  {r.Antibody}: {r.Reason}");
        }

        private static string FormatSuspectedAntibodyLine(string antibody, double probability,
            AnalysisResult analysis)
        {
            analysis.SuspectedStatistics.TryGetValue(antibody, out var stats);
            // A reconsidered rule-out (round 3 #1) is marked as such, never as an identification.
            if (analysis.ReconsideredRuleoutFor(antibody) is { } reconsidered)
                return $"  {antibody}  {probability * 100:F1}%  Ruled out; evidence suggests a false-negative rule-out " +
                       $"({reconsidered.LikelihoodRatioDisplay}:1). Not identified.";
            var id = stats != null ? $"  {stats.IdentificationDetail}" : "";
            return $"  {antibody}  {probability * 100:F1}%{id}";
        }

        private string AllSpecimensText()
        {
            var specimens = _db.GetAllSpecimens();
            var sb = new StringBuilder();
            sb.AppendLine($"ALL SPECIMENS ({specimens.Count})");
            sb.AppendLine(new string('=', 100));
            sb.AppendLine($"{"Accession",-20} {"Type",-8} {"Status",-14} {"Final ID",-30} {"Created",-12} {"Expiration",-12}");
            sb.AppendLine(new string('-', 100));
            foreach (var s in specimens)
            {
                var status = GetSpecimenStatus(s);
                var finalId = s.FinalAntibodies ?? "";
                if (finalId.Length > 28) finalId = finalId[..28] + "…";
                sb.AppendLine($"{s.AccessionNumber,-20} {s.Type,-8} {status,-14} {finalId,-30} {s.CreatedDate,-12} {s.ExpirationDate ?? "N/A",-12}");
            }
            return sb.ToString();
        }

        private string GetSpecimenStatus(Specimen s)
        {
            if (s.HasFinalCall) return "Confirmed";
            if (s.LastAnalyzedAt == null) return "Not analyzed";
            if (AnalysisCurrency.StaleReason(s, _db.LastAnalysisConfigurationChange(), _db.SettingsDrifted(s)) != null) return "Stale";
            return "Analyzed";
        }

        private string PendingWorkText()
        {
            var allSpecimens = _db.GetAllSpecimens().Where(s => s.IsActive).ToList();
            var pending = allSpecimens.Where(s => !s.HasFinalCall).ToList();
            var sb = new StringBuilder();
            var settings = ReportSettings;
            sb.AppendLine(settings.LabName.ToUpperInvariant());
            sb.AppendLine("PENDING WORK SUMMARY");
            sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm}");
            sb.AppendLine(new string('=', 78));
            sb.AppendLine($"Active specimens:  {allSpecimens.Count}");
            sb.AppendLine($"Confirmed:         {allSpecimens.Count(s => s.HasFinalCall)}");
            sb.AppendLine($"Pending:           {pending.Count}");
            sb.AppendLine();

            var notAnalyzed = pending.Where(s => s.LastAnalyzedAt == null).ToList();
            var configChanged = _db.LastAnalysisConfigurationChange();
            var stale = pending.Where(s => AnalysisCurrency.StaleReason(s, configChanged, _db.SettingsDrifted(s)) != null).ToList();
            var analyzed = pending.Where(s => s.LastAnalyzedAt != null && AnalysisCurrency.StaleReason(s, configChanged, _db.SettingsDrifted(s)) == null).ToList();

            if (notAnalyzed.Count > 0)
            {
                sb.AppendLine($"NOT YET ANALYZED ({notAnalyzed.Count}):");
                sb.AppendLine($"  {"Accession",-20} {"Type",-8} {"Expiration",-12} {"Previous Abs"}");
                sb.AppendLine("  " + new string('-', 64));
                foreach (var s in notAnalyzed)
                    sb.AppendLine($"  {s.AccessionNumber,-20} {s.Type,-8} {s.ExpirationDate ?? "N/A",-12} {s.PreviousAntibodies ?? ""}");
                sb.AppendLine();
            }

            if (stale.Count > 0)
            {
                sb.AppendLine($"STALE ANALYSIS ({stale.Count}):");
                sb.AppendLine($"  {"Accession",-20} {"Type",-8} {"Expiration",-12} {"Last Analyzed"}");
                sb.AppendLine("  " + new string('-', 64));
                foreach (var s in stale)
                {
                    sb.AppendLine($"  {s.AccessionNumber,-20} {s.Type,-8} {s.ExpirationDate ?? "N/A",-12} {s.LastAnalyzedAt ?? "—"}");
                    sb.AppendLine($"    {AnalysisCurrency.StaleReason(s, configChanged, _db.SettingsDrifted(s))}");
                }
                sb.AppendLine();
            }

            if (analyzed.Count > 0)
            {
                sb.AppendLine($"ANALYZED — AWAITING CONFIRMATION ({analyzed.Count}):");
                sb.AppendLine($"  {"Accession",-20} {"Type",-8} {"Expiration",-12} {"Top Suspected Ab"}");
                sb.AppendLine("  " + new string('-', 64));
                foreach (var s in analyzed)
                {
                    var top = _db.GetSpecimenAntibodies(s.AccessionNumber)
                        .OrderByDescending(a => a.Probability)
                        .FirstOrDefault();
                    var topLabel = top != null ? $"{top.Antibody} ({top.Probability * 100:F0}%)" : "None suspected";
                    sb.AppendLine($"  {s.AccessionNumber,-20} {s.Type,-8} {s.ExpirationDate ?? "N/A",-12} {topLabel}");
                }
                sb.AppendLine();
            }

            if (pending.Count == 0)
                sb.AppendLine("All active specimens have a confirmed antibody identification. No pending work.");

            return sb.ToString();
        }

        private string AllPanelsText()
        {
            var panels = _db.GetAllPanels();
            var nameW = ColumnWidth("Name", panels.Select(p => p.Name));
            var lotW = ColumnWidth("Lot", panels.Select(p => p.LotNumber ?? "N/A"));
            var vendorW = ColumnWidth("Vendor", panels.Select(p => p.Vendor ?? "N/A"));
            var cellsW = ColumnWidth("Cells", panels.Select(p => p.NumCells.ToString()));
            var expW = ColumnWidth("Expires", panels.Select(p => p.ExpirationDate ?? "N/A"));
            var lineW = nameW + lotW + vendorW + cellsW + expW + 4;
            var sb = new StringBuilder();
            sb.AppendLine($"ALL PANELS ({panels.Count})");
            sb.AppendLine(new string('=', lineW));
            sb.AppendLine(string.Join(" ",
                "Name".PadRight(nameW),
                "Lot".PadRight(lotW),
                "Vendor".PadRight(vendorW),
                "Cells".PadRight(cellsW),
                "Expires".PadRight(expW),
                "Typing"));
            sb.AppendLine(new string('-', lineW));
            foreach (var p in panels)
                sb.AppendLine(string.Join(" ",
                    p.Name.PadRight(nameW),
                    (p.LotNumber ?? "N/A").PadRight(lotW),
                    (p.Vendor ?? "N/A").PadRight(vendorW),
                    p.NumCells.ToString().PadRight(cellsW),
                    (p.ExpirationDate ?? "N/A").PadRight(expW),
                    PanelIntegrityCheck.Summarize(_db.GetPanelCells(p.PanelId)).Display));
            return sb.ToString();
        }

        private static int ColumnWidth(string header, IEnumerable<string> values) =>
            Math.Max(header.Length, values.Select(v => v.Length).DefaultIfEmpty(0).Max());

        // ── Report output audit ───────────────────────────────────────────────

        /// <summary>Records a printed report. Call after the print job was sent.</summary>
        public void RecordPrint(ReportType type, string? specimenId, int? panelId, string printedText,
            string? recipient = null) =>
            WithSettingsSnapshot(() =>
                RecordReportOutput(type, "print", specimenId, panelId, null, Encoding.UTF8.GetBytes(printedText), recipient));

        /// <summary>Longest recipient text kept on a report_output audit entry.</summary>
        public const int MaxRecipientLength = 200;

        /// <summary>
        /// Trims and collapses whitespace in a recipient ("Dr. Lee, 4 West, fax"); null when blank.
        /// Throws <see cref="ArgumentException"/> when longer than <see cref="MaxRecipientLength"/>.
        /// </summary>
        public static string? NormalizeRecipient(string? recipient)
        {
            if (string.IsNullOrWhiteSpace(recipient)) return null;
            var text = string.Join(" ", recipient.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (text.Length > MaxRecipientLength)
                throw new ArgumentException($"Recipient is longer than {MaxRecipientLength} characters.");
            return text;
        }

        public static bool IsSpecimenReport(ReportType t) =>
            t is ReportType.SpecimenSummary or ReportType.AnalysisResults or ReportType.ClinicalIdentification
                or ReportType.BenchWorksheet;

        public static bool IsPanelReport(ReportType t) => t is ReportType.PanelSummary or ReportType.PanelAntigram;

        /// <summary>
        /// Writes a report_output audit event: report type, output kind, file name,
        /// SHA-256 of what was issued, software version, and (for specimen reports) the
        /// identification and review state at that moment, and who the report was sent to when the
        /// user named a recipient (so an amended report can list whom to notify). Specimen and panel reports are
        /// attached to their specimen or panel so they appear on that record's timeline.
        /// </summary>
        private void RecordReportOutput(ReportType type, string output, string? specimenId, int? panelId,
            string? filePath, byte[] content, string? recipient = null)
        {
            recipient = NormalizeRecipient(recipient);
            string entityType = "report", entityId = type.ToString();
            string? finalAntibodies = null, reviewedBy = null;
            if (IsSpecimenReport(type) && specimenId != null)
            {
                entityType = "specimen";
                entityId = specimenId;
                var s = _db.GetSpecimen(specimenId);
                finalAntibodies = s?.FinalAntibodies;
                reviewedBy = s?.ReviewedBy;
            }
            else if (IsPanelReport(type) && panelId.HasValue)
            {
                entityType = "panel";
                entityId = panelId.Value.ToString(CultureInfo.InvariantCulture);
            }
            _db.AppendAudit("report_output", entityType, entityId, null, afterJson: JsonSerializer.Serialize(new
            {
                reportType = type.ToString(),
                output,
                file = filePath == null ? null : Path.GetFileName(filePath),
                sha256 = Convert.ToHexString(SHA256.HashData(content)),
                softwareVersion = SoftwareIdentity.Version,
                templateVersion = ReportTemplate.Version(ReportSettings),
                finalAntibodies,
                reviewedBy,
                recipient,
            }));
        }

        public static string ReportLabel(string? reportType) => reportType switch
        {
            nameof(ReportType.SpecimenSummary) => "Specimen Summary",
            nameof(ReportType.PanelSummary) => "Panel Summary",
            nameof(ReportType.AnalysisResults) => "Analysis Results",
            nameof(ReportType.ClinicalIdentification) => "Clinical Identification",
            nameof(ReportType.PanelAntigram) => "Panel Antigram",
            nameof(ReportType.AllPanels) => "All Panels",
            nameof(ReportType.AllSpecimens) => "All Specimens",
            nameof(ReportType.PendingWork) => "Pending Work",
            nameof(ReportType.BenchWorksheet) => "Bench Worksheet",
            _ => reportType ?? "Report",
        };

        // ── CSV Export ────────────────────────────────────────────────────────

        public void ExportToCsv(ReportType type, string filePath,
            string? specimenId = null, int? panelId = null, string? recipient = null)
        {
            recipient = NormalizeRecipient(recipient); // refuse an over-long recipient before writing the file
            WithSettingsSnapshot(() =>
            {
                WriteCsv(type, filePath, specimenId, panelId);
                RecordReportOutput(type, "csv", specimenId, panelId, filePath, File.ReadAllBytes(filePath), recipient);
            });
        }

        private void WriteCsv(ReportType type, string filePath, string? specimenId, int? panelId)
        {
            var config = new CsvConfiguration(CultureInfo.InvariantCulture);
            using var writer = new StreamWriter(filePath, false, Encoding.UTF8);
            using var csv = new CsvWriter(writer, config);

            switch (type)
            {
                case ReportType.AllSpecimens:
                    csv.WriteRecords(_db.GetAllSpecimens().Select(s => new
                    {
                        s.AccessionNumber, s.Type, s.CreatedDate, s.ExpirationDate, s.LastAnalyzedAt
                    }));
                    break;
                case ReportType.AllPanels:
                    csv.WriteRecords(_db.GetAllPanels().Select(p => new
                    {
                        p.Name, p.LotNumber, p.Vendor, p.NumCells, p.ExpirationDate
                    }));
                    break;
                case ReportType.SpecimenSummary when specimenId != null:
                    WriteSpecimenSummaryCsv(csv, specimenId);
                    break;
                case ReportType.PanelSummary when panelId.HasValue:
                    var cells = _db.GetPanelCells(panelId.Value);
                    var antigens = PanelCell.AntigensTypedOnAnyCell(
                        _db.GetPanelDisplayAntigens(panelId.Value), cells);
                    csv.WriteField("Cell");
                    foreach (var ag in antigens) csv.WriteField(ag);
                    csv.NextRecord();
                    foreach (var cell in cells)
                    {
                        csv.WriteField(cell.CellNumber);
                        foreach (var ag in antigens) csv.WriteField(cell.PrintedAntigen(ag));
                        csv.NextRecord();
                    }
                    break;
                default:
                    writer.Write(GeneratePreviewText(type, specimenId, panelId));
                    break;
            }
        }

        // ── PDF Export ────────────────────────────────────────────────────────

        public void ExportToPdf(ReportType type, string filePath,
            string? specimenId = null, int? panelId = null, string? recipient = null)
        {
            recipient = NormalizeRecipient(recipient);
            WithSettingsSnapshot(() => ExportToPdfCore(type, filePath, specimenId, panelId, recipient));
        }

        private void ExportToPdfCore(ReportType type, string filePath, string? specimenId, int? panelId, string? recipient)
        {
            var text = GeneratePreviewText(type, specimenId, panelId);
            var templated = type == ReportType.ClinicalIdentification;
            var settings = ReportSettings;
            var doc = new PdfDocument();
            doc.Info.Title = type.ToString();
            bool landscape = type is ReportType.ClinicalIdentification or ReportType.PanelAntigram or ReportType.BenchWorksheet;
            PdfPage NewPage()
            {
                var p = doc.AddPage();
                p.Size = PdfSharp.PageSize.Letter;
                if (landscape)
                    p.Orientation = PdfSharp.PageOrientation.Landscape;
                return p;
            }
            var page = NewPage();
            XGraphics? gfx = XGraphics.FromPdfPage(page);
            var fontSize = landscape ? 7 : 9;
            var font = new XFont("Courier New", fontSize);
            double x = 28, y = 28, lineH = landscape ? 10 : 13;
            // The template footer is repeated at the bottom of every page of the templated report.
            var footer = templated ? string.Join("  ", ReportTemplate.FooterLines(settings)) : "";
            double bottom = page.Height.Point - (templated ? 48 : 36);
            if (templated && ReportLogo.Resolve(settings) is string logoPath && DrawLogo(gfx, page, logoPath))
                y = 20 + ReportLogo.DrawHeightPoints + 8; // the text starts below the logo
            foreach (var line in text.Split('\n'))
            {
                if (y > bottom)
                {
                    gfx?.Dispose();
                    page = NewPage();
                    gfx = XGraphics.FromPdfPage(page);
                    y = 28;
                }
                gfx!.DrawString(line.TrimEnd(), font, XBrushes.Black,
                    new XRect(x, y, page.Width.Point - 56, lineH), XStringFormats.TopLeft);
                y += lineH;
            }
            gfx?.Dispose();
            if (templated)
                DrawPageFooters(doc, footer, $"{ReportLabel(type.ToString())} {specimenId}".Trim(),
                    ReportTemplate.Version(settings), fontSize);
            doc.Save(filePath);
            RecordReportOutput(type, "pdf", specimenId, panelId, filePath, Encoding.UTF8.GetBytes(text), recipient);
            doc.Dispose();
        }

        /// <summary>The logo at the top right of the first page, scaled to <see cref="ReportLogo.DrawHeightPoints"/>.</summary>
        private static bool DrawLogo(XGraphics gfx, PdfPage page, string logoPath)
        {
            try
            {
                using var image = XImage.FromFile(logoPath);
                var height = ReportLogo.DrawHeightPoints;
                var width = image.PointHeight > 0 ? image.PointWidth * height / image.PointHeight : height;
                width = Math.Min(width, 200);
                gfx.DrawImage(image, page.Width.Point - 28 - width, 20, width, height);
                return true;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or NotSupportedException)
            {
                AppLog.Info($"Report logo not drawn: {ex.Message}");
                return false;
            }
        }

        /// <summary>Footer text, the report and layout version, and "Page n of N" on every page.</summary>
        private static void DrawPageFooters(PdfDocument doc, string footer, string title, string layoutVersion, int fontSize)
        {
            var font = new XFont("Courier New", fontSize);
            for (var i = 0; i < doc.PageCount; i++)
            {
                var page = doc.Pages[i];
                using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                var y = page.Height.Point - 36;
                var width = page.Width.Point - 56;
                if (footer.Length > 0)
                    gfx.DrawString(footer, font, XBrushes.Black, new XRect(28, y, width, 12), XStringFormats.TopLeft);
                gfx.DrawString($"{title}   Layout {layoutVersion}   Page {i + 1} of {doc.PageCount}", font, XBrushes.Black,
                    new XRect(28, y + 12, width, 12), XStringFormats.TopRight);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    public enum DeidDateMode
    {
        /// <summary>Every date moves back by one random number of days per export, so intervals are kept.</summary>
        Shift,
        /// <summary>Dates are reduced to the year.</summary>
        YearOnly,
    }

    /// <summary>What to export: one specimen (<see cref="Accession"/>) or confirmed investigations identified between two dates.</summary>
    public sealed record DeidExportOptions(string? Accession, DateTime? From, DateTime? To, DeidDateMode DateMode);

    /// <summary>A built package: file name to content, before it is zipped.</summary>
    public sealed record DeidPackage(IReadOnlyDictionary<string, string> Files, int Cases, int FreeTextFields, int DateShiftDays);

    public sealed record DeidExportResult(string Path, int Cases, int FreeTextFields);

    /// <summary>Why a span of free text was removed (#32).</summary>
    public enum DeidRedactionKind
    {
        /// <summary>An MRN, accession, encounter, date of birth or full name HemoIQ knows. Never restorable.</summary>
        KnownIdentifier,
        /// <summary>One word of a patient's name, such as a surname that is also an antigen system (Kell, Lewis).</summary>
        PatientNamePart,
        /// <summary>An operator's initials.</summary>
        Operator,
        /// <summary>Text that looks like an MRN ("MRN: 12345").</summary>
        MrnPattern,
        /// <summary>A number of six or more digits.</summary>
        LongNumber,
        /// <summary>A date, shifted or reduced to the year like every other date. Never restorable.</summary>
        Date,
        /// <summary>Removed by the person reviewing the export.</summary>
        Manual,
    }

    /// <summary>One piece of a free-text value: kept text, or a span with its replacement.</summary>
    public sealed class DeidSegment
    {
        public const string ManualReplacement = "[redacted]";

        public DeidSegment(string original, string? replacement = null, DeidRedactionKind? kind = null, bool canRestore = false)
        {
            Original = original;
            Replacement = replacement;
            Kind = kind;
            CanRestore = canRestore;
        }

        public string Original { get; }
        /// <summary>The text exported in place of <see cref="Original"/>; null for kept text.</summary>
        public string? Replacement { get; internal set; }
        public DeidRedactionKind? Kind { get; internal set; }
        /// <summary>True when the reviewer may put the original text back (with a reason).</summary>
        public bool CanRestore { get; }
        public bool Restored { get; private set; }
        public string? RestoreReason { get; private set; }

        public bool IsAutomatic => Kind is not null and not DeidRedactionKind.Manual;
        /// <summary>True when the exported text differs from the original here.</summary>
        public bool IsRedacted => Replacement != null && !Restored;
        public string Text => IsRedacted ? Replacement! : Original;

        internal void Restore(string reason)
        {
            Restored = true;
            RestoreReason = reason;
        }

        internal void Unrestore()
        {
            Restored = false;
            RestoreReason = null;
        }
    }

    /// <summary>
    /// One distinct free-text value of an export under review (#32), wherever it appears: its original
    /// text, the automatic redactions, and the reviewer's changes. <see cref="FinalText"/> is exported.
    /// </summary>
    public sealed class DeidFreeTextField
    {
        private readonly List<string> _locations = new();

        public DeidFreeTextField(string original, List<DeidSegment> segments)
        {
            Original = original;
            Segments = segments;
        }

        public string Original { get; }
        public List<DeidSegment> Segments { get; }
        public IReadOnlyList<string> Locations => _locations;
        public string Location => string.Join(", ", _locations);
        public string FinalText => string.Concat(Segments.Select(s => s.Text));
        public int RedactionCount => Segments.Count(s => s.IsRedacted);

        internal void AddLocation(string location)
        {
            if (!_locations.Contains(location, StringComparer.Ordinal)) _locations.Add(location);
        }

        /// <summary>Puts back the original text of an automatic redaction. A reason is required and audited.</summary>
        public void Restore(DeidSegment segment, string reason)
        {
            ArgumentNullException.ThrowIfNull(segment);
            if (!Segments.Contains(segment)) throw new ArgumentException("The segment is not part of this field.", nameof(segment));
            if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("Give a reason for restoring the text.", nameof(reason));
            if (!segment.IsRedacted || !segment.IsAutomatic) throw new InvalidOperationException("Only an automatic redaction can be restored.");
            if (!segment.CanRestore)
                throw new InvalidOperationException(segment.Kind == DeidRedactionKind.Date
                    ? "Dates are always shifted or reduced to the year; a date cannot be restored."
                    : "This is a known patient, specimen or operator identifier; it cannot be restored.");
            segment.Restore(reason.Trim());
        }

        /// <summary>Undoes a restoration (the automatic redaction applies again).</summary>
        public void Unrestore(DeidSegment segment)
        {
            ArgumentNullException.ThrowIfNull(segment);
            segment.Unrestore();
        }

        /// <summary>
        /// Removes every occurrence of <paramref name="text"/> (ignoring case) from the kept text of this
        /// field; returns how many were removed. Exported as <see cref="DeidSegment.ManualReplacement"/>.
        /// </summary>
        public int Redact(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;
            var needle = text.Trim();
            var count = 0;
            for (var i = 0; i < Segments.Count; i++)
            {
                var seg = Segments[i];
                if (seg.Kind != null && !seg.Restored) continue;
                var source = seg.Original;
                var at = source.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
                if (at < 0) continue;
                if (seg.Restored)
                {
                    // Restored text that holds the term: the automatic redaction applies again.
                    seg.Unrestore();
                    count++;
                    continue;
                }
                var pieces = new List<DeidSegment>();
                var from = 0;
                while (at >= 0)
                {
                    if (at > from) pieces.Add(new DeidSegment(source[from..at]));
                    pieces.Add(new DeidSegment(source.Substring(at, needle.Length), DeidSegment.ManualReplacement, DeidRedactionKind.Manual));
                    count++;
                    from = at + needle.Length;
                    at = source.IndexOf(needle, from, StringComparison.OrdinalIgnoreCase);
                }
                if (from < source.Length) pieces.Add(new DeidSegment(source[from..]));
                Segments.RemoveAt(i);
                Segments.InsertRange(i, pieces);
                i += pieces.Count - 1;
            }
            return count;
        }

        /// <summary>Undoes a manual redaction.</summary>
        public void Unredact(DeidSegment segment)
        {
            ArgumentNullException.ThrowIfNull(segment);
            if (segment.Kind != DeidRedactionKind.Manual) throw new InvalidOperationException("Only a manual redaction can be undone here.");
            var i = Segments.IndexOf(segment);
            if (i < 0) throw new ArgumentException("The segment is not part of this field.", nameof(segment));
            // Join the text back with its kept neighbours, so a later search can match across it.
            var start = i;
            while (start > 0 && Segments[start - 1].Kind == null) start--;
            var end = i;
            while (end + 1 < Segments.Count && Segments[end + 1].Kind == null) end++;
            var joined = string.Concat(Segments.Skip(start).Take(end - start + 1).Select(s => s.Original));
            Segments.RemoveRange(start, end - start + 1);
            Segments.Insert(start, new DeidSegment(joined));
        }
    }

    /// <summary>A de-identified export waiting for its free-text review (#32). Holds the export's codes in memory only.</summary>
    public sealed class DeidReview
    {
        internal DeidReview(DeidExportOptions options, DeidentifiedExport.Context context, IReadOnlyList<DeidFreeTextField> fields, int cases)
        {
            Options = options;
            Context = context;
            Fields = fields;
            Cases = cases;
        }

        public DeidExportOptions Options { get; }
        internal DeidentifiedExport.Context Context { get; }
        public IReadOnlyList<DeidFreeTextField> Fields { get; }
        public int Cases { get; }
        public int AutomaticRedactions => Fields.Sum(f => f.Segments.Count(s => s.IsAutomatic && s.IsRedacted));
        public int ManualRedactions => Fields.Sum(f => f.Segments.Count(s => s.Kind == DeidRedactionKind.Manual));
        public int Restorations => Fields.Sum(f => f.Segments.Count(s => s.Restored));

        /// <summary>Redacts <paramref name="text"/> in every field; returns how many occurrences were removed.</summary>
        public int RedactEverywhere(string text) => Fields.Sum(f => f.Redact(text));
    }

    /// <summary>
    /// De-identified case export for teaching and external review (#19). Exports panels (lot, cells,
    /// antigen typing), runs and reactions, the analysis results and the final identification, and
    /// comments, as a ZIP with cases.json, cases.csv, reactions.csv, panel_cells.csv and a README.
    /// <para>
    /// Removed: patient name, MRN, date of birth, encounter, accession numbers, collector, locations,
    /// ordering provider, operator logins, initials and names, and panel donor ids. Accessions,
    /// patients, panels and operators get random codes that are consistent within one export and
    /// are kept only in memory, never written with it. Dates move back by one random offset per
    /// export (intervals kept) or are reduced to the year. Free-text comments are scrubbed of the
    /// identifiers HemoIQ knows (MRN, accession, the patient's names, operators) and of MRN-like and
    /// long number patterns, but free text can still hold identifiers HemoIQ cannot recognize, so
    /// the person exporting must review it before sharing.
    /// </para>
    /// Needs <see cref="Permission.ExportDeidentifiedCases"/>; audited as <c>export_deidentified</c>
    /// with the scope and the number of cases, never the content.
    /// </summary>
    public static class DeidentifiedExport
    {
        public const string Format = "hemoiq-deidentified-cases";
        public const string AuditAction = "export_deidentified";
        public const string Removed = "[removed]";

        public const string FreeTextWarning =
            "Free-text comments were scrubbed of known identifiers (MRN, accession, patient names, operators) " +
            "and of MRN-like and long number patterns, but may still contain identifying details. " +
            "Review every comment before sharing this package.";

        /// <summary>The specimens an export covers: the one accession, or confirmed investigations identified in the date range.</summary>
        public static List<Specimen> SelectCases(DatabaseService db, DeidExportOptions options)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(options);
            if (!string.IsNullOrWhiteSpace(options.Accession))
            {
                var s = db.GetSpecimen(options.Accession.Trim());
                return s == null ? new List<Specimen>() : new List<Specimen> { s };
            }
            var from = options.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "0000-00-00";
            var to = options.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "9999-99-99";
            return db.GetAllSpecimens()
                .Where(s => s.HasFinalCall && !string.IsNullOrEmpty(s.IdentifiedAt))
                .Where(s =>
                {
                    var day = s.IdentifiedAt!.Length >= 10 ? s.IdentifiedAt[..10] : s.IdentifiedAt;
                    return string.CompareOrdinal(day, from) >= 0 && string.CompareOrdinal(day, to) <= 0;
                })
                .OrderBy(s => s.IdentifiedAt, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>Builds, zips, writes and audits the export. Requires Export de-identified cases.</summary>
        public static DeidExportResult Export(DatabaseService db, DeidExportOptions options, string zipPath)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(options);
            AccessControl.Demand(db, Permission.ExportDeidentifiedCases);
            var package = Build(db, options);
            if (package.Cases == 0)
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(options.Accession)
                    ? "No confirmed investigations were identified in that date range."
                    : $"Specimen {options.Accession!.Trim()} was not found.");
            WriteZip(package, zipPath);
            db.AppendAudit(AuditAction, "export", null, null, afterJson: JsonSerializer.Serialize(new
            {
                scope = string.IsNullOrWhiteSpace(options.Accession) ? "date_range" : "specimen",
                accession = string.IsNullOrWhiteSpace(options.Accession) ? null : options.Accession.Trim(),
                from = options.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                to = options.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                dates = options.DateMode == DeidDateMode.Shift ? "shifted" : "year_only",
                cases = package.Cases,
                file = Path.GetFileName(zipPath),
            }));
            return new DeidExportResult(zipPath, package.Cases, package.FreeTextFields);
        }

        public static void WriteZip(DeidPackage package, string zipPath)
        {
            ArgumentNullException.ThrowIfNull(package);
            if (File.Exists(zipPath)) File.Delete(zipPath);
            using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            foreach (var (name, content) in package.Files)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        }

        /// <summary>Builds the package in memory. Writes nothing and checks no permission (see <see cref="Export"/>).</summary>
        public static DeidPackage Build(DatabaseService db, DeidExportOptions options)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(options);
            var ctx = new Context(options.DateMode, RandomNumberGenerator.GetInt32(30, 3651), AllowList(db.Settings.Current.DeidAllowList));
            return BuildCore(db, options, ctx);
        }

        /// <summary>
        /// Free-text review (#32), step 1: builds the export in memory and returns every distinct
        /// free-text value with its automatic redactions marked. Nothing is written. Needs Export
        /// de-identified cases. The person can restore an automatic redaction (with a reason) or redact
        /// more; <see cref="Export(DatabaseService, DeidReview, string)"/> then writes exactly the reviewed text.
        /// </summary>
        public static DeidReview PrepareReview(DatabaseService db, DeidExportOptions options)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(options);
            AccessControl.Demand(db, Permission.ExportDeidentifiedCases);
            var ctx = new Context(options.DateMode, RandomNumberGenerator.GetInt32(30, 3651), AllowList(db.Settings.Current.DeidAllowList));
            var package = BuildCore(db, options, ctx);
            if (package.Cases == 0)
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(options.Accession)
                    ? "No confirmed investigations were identified in that date range."
                    : $"Specimen {options.Accession!.Trim()} was not found.");
            return new DeidReview(options, ctx, ctx.Recorded, package.Cases);
        }

        /// <summary>
        /// Free-text review, step 2: builds the package again with the same codes and date offset, uses
        /// the reviewed text for every free-text value, writes the ZIP and audits the export with the
        /// number of automatic and manual redactions and each restoration's location and reason (never
        /// the text). Refused when the data changed since the review.
        /// </summary>
        public static DeidExportResult Export(DatabaseService db, DeidReview review, string zipPath)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(review);
            AccessControl.Demand(db, Permission.ExportDeidentifiedCases);
            var ctx = review.Context;
            ctx.BeginApply(review.Fields);
            var package = BuildCore(db, review.Options, ctx);
            if (package.Cases != review.Cases || ctx.UnreviewedSeen)
                throw new InvalidOperationException("The cases changed after the review. Start the export again and review the free text.");
            WriteZip(package, zipPath);
            var options = review.Options;
            db.AppendAudit(AuditAction, "export", null, null, afterJson: JsonSerializer.Serialize(new
            {
                scope = string.IsNullOrWhiteSpace(options.Accession) ? "date_range" : "specimen",
                accession = string.IsNullOrWhiteSpace(options.Accession) ? null : options.Accession.Trim(),
                from = options.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                to = options.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                dates = options.DateMode == DeidDateMode.Shift ? "shifted" : "year_only",
                cases = package.Cases,
                file = Path.GetFileName(zipPath),
                reviewed = true,
                freeTextValues = review.Fields.Count,
                automaticRedactions = review.Fields.Sum(x => x.Segments.Count(sg => sg.IsAutomatic && sg.IsRedacted)),
                manualRedactions = review.Fields.Sum(x => x.Segments.Count(sg => sg.Kind == DeidRedactionKind.Manual)),
                restored = review.Fields.SelectMany(x => x.Segments.Where(sg => sg.Restored)
                    .Select(sg => new { location = x.Location, kind = sg.Kind.ToString(), reason = sg.RestoreReason })).ToList(),
            }));
            return new DeidExportResult(zipPath, package.Cases, package.FreeTextFields);
        }

        /// <summary>The lab allow-list (Preferences): comma-, semicolon- or line-separated words.</summary>
        public static IReadOnlyCollection<string> AllowList(string? text) =>
            (text ?? "").Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(t => t.Length > 0)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

        private static DeidPackage BuildCore(DatabaseService db, DeidExportOptions options, Context ctx)
        {
            var cases = SelectCases(db, options);
            ctx.AddOperators(db.GetUsers());

            // Register every identifier first, so free text in one case can be scrubbed of another's.
            foreach (var s in cases)
            {
                ctx.CaseCode(s.AccessionNumber);
                var patient = db.GetPatient(s.Mrn);
                ctx.AddPatient(s.Mrn, patient);
                ctx.AddForbidden(s.SourceAccession, s.EncounterNumber, s.Collector, s.OrderingProvider);
                ctx.AddOperatorToken(s.IdentifiedBy);
                ctx.AddOperatorToken(s.ReviewedBy);
            }

            var caseNodes = new JsonArray();
            var panelIds = new SortedSet<int>();
            var caseRows = new List<string[]>();
            var reactionRows = new List<string[]>();
            foreach (var s in cases)
            {
                var patient = db.GetPatient(s.Mrn);
                var runs = db.GetAllSpecimenRuns(s.AccessionNumber);
                var linked = db.GetSpecimenPanels(s.AccessionNumber);
                foreach (var p in linked) panelIds.Add(p.PanelId);
                foreach (var r in runs) panelIds.Add(r.PanelId);
                var snapshot = db.GetLatestAnalysisSnapshot(s.AccessionNumber);
                var code = ctx.CaseCode(s.AccessionNumber);

                var runNodes = new JsonArray();
                foreach (var run in runs)
                {
                    var reactions = new JsonArray();
                    foreach (var rx in db.GetReactions(run.RunId).OrderBy(r => r.CellNumber, StringComparer.Ordinal))
                    {
                        var extra = new JsonObject();
                        foreach (var (phase, grade) in rx.ExtraPhases.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                            extra[phase] = grade;
                        reactions.Add(new JsonObject
                        {
                            ["cell"] = rx.CellNumber, ["IS"] = rx.IS, ["37C"] = rx.C37, ["AHG"] = rx.AHG, ["CC"] = rx.CC,
                            ["extraPhases"] = extra,
                        });
                        reactionRows.Add(new[]
                        {
                            code, ctx.PanelCode(run.PanelId), run.RunId.ToString(CultureInfo.InvariantCulture),
                            run.CellTreatment.ToString(), run.SerumTreatment.ToString(), rx.CellNumber,
                            rx.IS, rx.C37, rx.AHG, rx.CC,
                            string.Join("; ", rx.ExtraPhases.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}")),
                        });
                    }
                    runNodes.Add(new JsonObject
                    {
                        ["panel"] = ctx.PanelCode(run.PanelId),
                        ["run"] = run.RunId,
                        ["cellTreatment"] = run.CellTreatment.ToString(),
                        ["serumTreatment"] = run.SerumTreatment.ToString(),
                        ["label"] = ctx.FreeText(run.Label, location: "Run label"),
                        ["created"] = ctx.Date(run.CreatedDate),
                        ["reactions"] = reactions,
                    });
                }

                var analysis = new JsonObject
                {
                    ["suspected"] = new JsonArray(db.GetSpecimenAntibodies(s.AccessionNumber)
                        .Select(a => (JsonNode)new JsonObject { ["antibody"] = a.Antibody, ["probability"] = Math.Round(a.Probability, 4) }).ToArray()),
                    ["ruledOut"] = new JsonArray(db.GetSpecimenRuleouts(s.AccessionNumber)
                        .Select(r => (JsonNode)new JsonObject { ["antibody"] = r.Antibody, ["ruleoutCount"] = r.RuleoutCount, ["note"] = ctx.FreeText(r.Note, location: "Rule-out note") }).ToArray()),
                };
                if (snapshot != null)
                    analysis["latestAnalysis"] = new JsonObject
                    {
                        ["analyzedAt"] = ctx.Date(snapshot.AnalyzedAtUtc),
                        ["analyzedBy"] = ctx.OperatorCode(snapshot.AnalyzedBy),
                        ["softwareVersion"] = snapshot.SoftwareVersion,
                        ["ruleEngineVersion"] = snapshot.RuleEngineVersion,
                        ["settings"] = ctx.Json(snapshot.SettingsJson),
                        ["ruledOut"] = ctx.Json(snapshot.RuledOutJson),
                        ["suspected"] = ctx.Json(snapshot.SuspectedJson),
                        ["acs"] = ctx.Json(snapshot.AcsJson),
                        ["additionalTesting"] = new JsonArray(snapshot.AdditionalTesting.Select(t => (JsonNode?)ctx.FreeText(t, location: "Additional testing")).ToArray()),
                    };

                caseNodes.Add(new JsonObject
                {
                    ["case"] = code,
                    ["patient"] = ctx.PatientCode(s.Mrn),
                    ["specimenType"] = s.Type,
                    ["eluateOf"] = string.IsNullOrWhiteSpace(s.SourceAccession) ? null : ctx.KnownCaseCode(s.SourceAccession),
                    ["created"] = ctx.Date(s.CreatedDate),
                    ["collected"] = ctx.Date(s.CollectedAt),
                    ["received"] = ctx.Date(s.ReceivedAt),
                    ["expires"] = ctx.Date(s.ExpirationDate),
                    ["patientInformation"] = patient == null ? null : new JsonObject
                    {
                        ["sex"] = patient.Sex,
                        ["bloodBankComments"] = ctx.FreeText(patient.BloodBankComments, comment: true, location: "Patient blood bank comments"),
                        ["transfusionRequirements"] = ctx.FreeText(patient.TransfusionRequirements, comment: true, location: "Transfusion requirements"),
                        ["antigenNegative"] = patient.AntigenNegative,
                        ["hpcTransplant"] = patient.HpcTransplant,
                        ["hpcTransplantDate"] = ctx.Date(patient.HpcTransplantDate),
                    },
                    ["clinical"] = new JsonObject
                    {
                        ["phenotype"] = s.Phenotype,
                        ["genotype"] = s.Genotype,
                        ["previousAntibodies"] = s.PreviousAntibodies,
                        ["datPolyspecific"] = s.DatResult,
                        ["datIgG"] = s.DatIgg,
                        ["datC3"] = s.DatC3,
                        ["hemolysis"] = s.Hemolysis,
                        ["transfusionStatus"] = s.TransfusionStatus,
                        ["lastTransfusion"] = ctx.Date(s.LastTransfusionDate),
                        ["transfusionProducts"] = s.TransfusionProducts,
                        ["transfusionUnits"] = s.TransfusionUnits,
                        ["pregnancyStatus"] = s.PregnancyStatus,
                        ["pregnancyEnded"] = ctx.Date(s.PregnancyEndDate),
                        ["rhig"] = ctx.Date(s.RhigDate),
                    },
                    ["notes"] = ctx.FreeText(s.Notes, comment: true, location: "Specimen notes"),
                    ["panels"] = new JsonArray(linked.Select(p => (JsonNode?)ctx.PanelCode(p.PanelId)).ToArray()),
                    ["runs"] = runNodes,
                    ["analysis"] = analysis,
                    ["finalIdentification"] = new JsonObject
                    {
                        ["antibodies"] = s.FinalAntibodies,
                        ["comment"] = ctx.FreeText(s.FinalComment, comment: true, location: "Final identification comment"),
                        ["identifiedBy"] = ctx.OperatorCode(s.IdentifiedBy),
                        ["identifiedAt"] = ctx.Date(s.IdentifiedAt),
                        ["reviewedBy"] = ctx.OperatorCode(s.ReviewedBy),
                        ["reviewedAt"] = ctx.Date(s.ReviewedAt),
                    },
                });
                caseRows.Add(new[]
                {
                    code, ctx.PatientCode(s.Mrn) ?? "", s.Type, ctx.Date(s.CollectedAt) ?? "", ctx.Date(s.ReceivedAt) ?? "",
                    s.FinalAntibodies ?? "", ctx.Date(s.IdentifiedAt) ?? "", ctx.OperatorCode(s.IdentifiedBy) ?? "",
                    ctx.OperatorCode(s.ReviewedBy) ?? "", s.DatResult ?? "", s.TransfusionStatus,
                    ctx.FreeText(s.FinalComment, location: "Final identification comment") ?? "",
                });
            }

            var panelNodes = new JsonArray();
            var cellRows = new List<string[]>();
            foreach (var id in panelIds)
            {
                var panel = db.GetPanel(id);
                if (panel == null) continue;
                var cells = new JsonArray();
                foreach (var cell in db.GetPanelCells(id))
                {
                    var antigens = new JsonObject();
                    foreach (var ag in AntigenConstants.Antigens)
                        if (cell.Antigens.TryGetValue(ag, out var v)) antigens[ag] = v;
                    cells.Add(new JsonObject
                    {
                        ["cell"] = cell.CellNumber,
                        ["rhPhenotype"] = cell.RhPhenotype,
                        ["specialTypes"] = ctx.FreeText(cell.SpecialTypes, location: "Panel cell special types"),
                        ["antigens"] = antigens,
                    });
                    cellRows.Add(new[] { ctx.PanelCode(id), cell.CellNumber, cell.RhPhenotype ?? "" }
                        .Concat(AntigenConstants.Antigens.Select(ag => cell.Antigens.GetValueOrDefault(ag) ?? "")).ToArray());
                }
                panelNodes.Add(new JsonObject
                {
                    ["panel"] = ctx.PanelCode(id),
                    ["name"] = ctx.FreeText(panel.Name, location: "Panel name"),
                    ["vendor"] = panel.Vendor,
                    ["lot"] = panel.LotNumber,
                    ["catalogNumber"] = panel.CatalogNumber,
                    ["productLine"] = panel.ProductLine,
                    ["enzymeTreated"] = panel.EnzymeTreated,
                    ["expires"] = ctx.Date(panel.ExpirationDate),
                    ["cells"] = cells,
                });
            }

            var root = new JsonObject
            {
                ["format"] = Format,
                ["version"] = 1,
                ["software"] = SoftwareIdentity.Version,
                ["dates"] = options.DateMode == DeidDateMode.Shift
                    ? "Every date was moved back by the same random number of days; intervals between dates are kept."
                    : "Dates are reduced to the year.",
                ["notice"] = "De-identified for teaching or external review. Results are evidence, not a diagnosis. " + FreeTextWarning,
                ["cases"] = caseNodes,
                ["panels"] = panelNodes,
            };

            var files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["README.txt"] = Readme(cases.Count, options.DateMode, ctx.FreeTextFields),
                ["cases.json"] = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
                ["cases.csv"] = Csv(new[] { "case", "patient", "specimen_type", "collected", "received", "final_antibodies",
                    "identified_at", "identified_by", "reviewed_by", "dat", "transfusion_status", "final_comment" }, caseRows),
                ["reactions.csv"] = Csv(new[] { "case", "panel", "run", "cell_treatment", "serum_treatment", "cell",
                    "IS", "37C", "AHG", "CC", "extra_phases" }, reactionRows),
                ["panel_cells.csv"] = Csv(new[] { "panel", "cell", "rh_phenotype" }.Concat(AntigenConstants.Antigens).ToArray(), cellRows),
            };
            // Last line of defense: no registered identifier may survive anywhere in the package.
            foreach (var name in files.Keys.ToList())
                files[name] = ctx.ScrubKnown(files[name]);
            return new DeidPackage(files, cases.Count, ctx.FreeTextFields, options.DateMode == DeidDateMode.Shift ? ctx.ShiftDays : 0);
        }

        private static string Readme(int cases, DeidDateMode mode, int freeText) =>
            "HemoIQ de-identified case export" + Environment.NewLine + Environment.NewLine +
            $"{cases} case(s). Files: cases.json (everything), cases.csv, reactions.csv, panel_cells.csv." + Environment.NewLine +
            "Patient name, MRN, date of birth, encounter, accession numbers, collector, locations, ordering provider, " +
            "operator names, logins and initials, and panel donor ids were removed. Cases, patients, panels and operators " +
            "carry random codes that are consistent within this export only; the key is not saved anywhere." + Environment.NewLine +
            (mode == DeidDateMode.Shift
                ? "Every date was moved back by one random number of days, so intervals between dates are kept."
                : "Dates are reduced to the year.") + Environment.NewLine + Environment.NewLine +
            $"{freeText} free-text field(s) are included. {FreeTextWarning}" + Environment.NewLine + Environment.NewLine +
            "Results are evidence for trained staff, not a diagnosis." + Environment.NewLine;

        private static string Csv(string[] header, IEnumerable<string[]> rows)
        {
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(",", header.Select(CsvField)));
            foreach (var row in rows) sb.AppendLine(string.Join(",", row.Select(CsvField)));
            return sb.ToString();
        }

        private static string CsvField(string? value)
        {
            var v = value ?? "";
            // Keep a spreadsheet from treating a value as a formula.
            if (v.Length > 0 && (v[0] == '=' || v[0] == '@'))
                v = "'" + v;
            return v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + v.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : v;
        }

        /// <summary>The per-export code maps, date offset and scrubbing. Never stored.</summary>
        internal sealed class Context
        {
            private static readonly Regex IsoDate = new(@"\b(\d{4})-(\d{2})-(\d{2})(?:[ T](\d{2}):(\d{2})(?::(\d{2})(?:\.\d+)?)?(?:Z|[+-]\d{2}:\d{2})?)?\b",
                RegexOptions.CultureInvariant);
            private static readonly Regex MrnLike = new(@"\b(?:MRN|MR#|medical record(?: number)?)\s*[:#]?\s*[A-Za-z0-9-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            private static readonly Regex LongNumber = new(@"(?<!\w|\d\.)\d{6,}(?!\w|\.\d)", RegexOptions.CultureInvariant);
            private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

            private readonly DeidDateMode _mode;
            private readonly Dictionary<string, string> _cases = new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, string> _patients = new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<int, string> _panels = new();
            private readonly Dictionary<string, string> _operators = new(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<string> _codes = new(StringComparer.Ordinal);
            /// <summary>Identifier → replacement, applied to free text (and, for long ones, to the whole package).</summary>
            private readonly Dictionary<string, string> _tokens = new(StringComparer.OrdinalIgnoreCase);

            public Context(DeidDateMode mode, int shiftDays, IReadOnlyCollection<string>? allowList = null)
            {
                _mode = mode;
                ShiftDays = shiftDays;
                _allow = new HashSet<string>(allowList ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            }

            private readonly HashSet<string> _allow;
            /// <summary>Review mode: original text → reviewed field. Null while recording.</summary>
            private Dictionary<string, DeidFreeTextField>? _applied;
            private readonly Dictionary<string, DeidFreeTextField> _recorded = new(StringComparer.Ordinal);

            public int ShiftDays { get; }
            public int FreeTextFields { get; private set; }

            /// <summary>Every distinct free-text value seen while building, in first-seen order.</summary>
            public IReadOnlyList<DeidFreeTextField> Recorded => _recorded.Values.ToList();

            /// <summary>True when a build in apply mode met free text that was not reviewed.</summary>
            public bool UnreviewedSeen { get; private set; }

            public void BeginApply(IReadOnlyList<DeidFreeTextField> fields)
            {
                _applied = fields.ToDictionary(x => x.Original, StringComparer.Ordinal);
                FreeTextFields = 0;
                UnreviewedSeen = false;
            }

            private string NewCode(string prefix)
            {
                string code;
                do code = prefix + "-" + RandomNumberGenerator.GetString(CodeAlphabet, 6);
                while (!_codes.Add(code));
                return code;
            }

            public string CaseCode(string accession)
            {
                if (!_cases.TryGetValue(accession, out var code))
                {
                    _cases[accession] = code = NewCode("CASE");
                    AddToken(accession, code);
                }
                return code;
            }

            /// <summary>The code of a case in this export; <see cref="Removed"/> for an accession outside it.</summary>
            public string KnownCaseCode(string accession) =>
                _cases.TryGetValue(accession.Trim(), out var code) ? code : Removed;

            public string? PatientCode(string? mrn)
            {
                if (string.IsNullOrWhiteSpace(mrn)) return null;
                return _patients.TryGetValue(mrn.Trim(), out var code) ? code : Removed;
            }

            public void AddPatient(string? mrn, Patient? patient)
            {
                if (string.IsNullOrWhiteSpace(mrn)) return;
                var key = mrn.Trim();
                if (!_patients.TryGetValue(key, out var code))
                    _patients[key] = code = NewCode("PT");
                AddToken(key, code);
                if (patient == null) return;
                AddToken(patient.DateOfBirth, Removed);
                if (string.IsNullOrWhiteSpace(patient.Name)) return;
                AddToken(patient.Name.Trim(), "[patient]");
                foreach (var part in Regex.Split(patient.Name, @"[^\p{L}'-]+").Where(p => p.Length >= 2))
                    AddToken(part, "[patient]");
            }

            public string PanelCode(int panelId)
            {
                if (!_panels.TryGetValue(panelId, out var code))
                    _panels[panelId] = code = NewCode("PNL");
                return code;
            }

            public void AddOperators(IEnumerable<AppUser> users)
            {
                foreach (var u in users)
                {
                    var code = OperatorCode(u.Login)!;
                    _operators[u.Initials] = code;
                    AddToken(u.Initials, code);
                    if (!string.IsNullOrWhiteSpace(u.Name))
                    {
                        _operators[u.Name.Trim()] = code;
                        AddToken(u.Name.Trim(), code);
                    }
                }
            }

            public void AddOperatorToken(string? initialsOrLogin)
            {
                if (string.IsNullOrWhiteSpace(initialsOrLogin)) return;
                AddToken(initialsOrLogin.Trim(), OperatorCode(initialsOrLogin)!);
            }

            public string? OperatorCode(string? initialsOrLogin)
            {
                if (string.IsNullOrWhiteSpace(initialsOrLogin)) return null;
                var key = initialsOrLogin.Trim();
                if (!_operators.TryGetValue(key, out var code))
                {
                    _operators[key] = code = NewCode("OP");
                    AddToken(key, code);
                }
                return code;
            }

            public void AddForbidden(params string?[] values)
            {
                foreach (var v in values) AddToken(v, Removed);
            }

            private void AddToken(string? value, string replacement)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                var v = value.Trim();
                if (v.Length < 2) return;
                _tokens.TryAdd(v, replacement);
            }

            /// <summary>A date in its stored format, moved by the export's offset, or reduced to the year.</summary>
            public string? Date(string? stored)
            {
                if (string.IsNullOrWhiteSpace(stored)) return null;
                var t = stored.Trim();
                if (t.Length >= 4 && _mode == DeidDateMode.YearOnly && int.TryParse(t[..4], NumberStyles.None, CultureInfo.InvariantCulture, out _))
                    return t[..4];
                if (DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
                {
                    var shifted = parsed.AddDays(-ShiftDays);
                    string format = t.Length switch
                    {
                        10 => "yyyy-MM-dd",
                        16 => "yyyy-MM-dd HH:mm",
                        19 => t[10] == 'T' ? "yyyy-MM-ddTHH:mm:ss" : "yyyy-MM-dd HH:mm:ss",
                        _ => "o",
                    };
                    return shifted.ToString(format, CultureInfo.InvariantCulture);
                }
                return Removed;
            }

            /// <summary>
            /// Free text with known identifiers, MRN-like and long numbers removed and dates shifted. While
            /// recording, each distinct value is kept with its redactions for review; when applying a
            /// review, the reviewed text is returned.
            /// </summary>
            public string? FreeText(string? text, bool comment = false, string location = "Free text")
            {
                if (string.IsNullOrWhiteSpace(text)) return string.IsNullOrEmpty(text) ? null : text;
                if (comment) FreeTextFields++;
                if (_applied != null)
                {
                    if (_applied.TryGetValue(text, out var reviewed)) return reviewed.FinalText;
                    UnreviewedSeen = true;
                    return Removed;
                }
                if (!_recorded.TryGetValue(text, out var field))
                {
                    field = new DeidFreeTextField(text, Redact(text));
                    _recorded[text] = field;
                }
                field.AddLocation(location);
                return field.FinalText;
            }

            /// <summary>The automatic redactions of <paramref name="text"/> as segments (kept text and replaced spans).</summary>
            private List<DeidSegment> Redact(string text)
            {
                var spans = new List<(int Start, int Length, string Replacement, DeidRedactionKind Kind, bool CanRestore)>();
                void Offer(int start, int length, string replacement, DeidRedactionKind kind, bool canRestore)
                {
                    if (canRestore && _allow.Contains(text.Substring(start, length).Trim())) return;
                    var end = start + length;
                    var overlapping = spans.Where(s => s.Start < end && start < s.Start + s.Length).ToList();
                    if (overlapping.Count == 0)
                    {
                        spans.Add((start, length, replacement, kind, canRestore));
                        return;
                    }
                    // A wider match (such as "MRN: 12345" around a known MRN) replaces the matches it contains.
                    if (overlapping.All(s => start <= s.Start && s.Start + s.Length <= end) && overlapping.Any(s => s.Length < length))
                    {
                        foreach (var s in overlapping) spans.Remove(s);
                        spans.Add((start, length, replacement, kind, canRestore && overlapping.All(s => s.CanRestore)));
                    }
                }

                // Longest first, so "Smith, Jane" is replaced before "Smith".
                foreach (var (token, replacement) in _tokens.OrderByDescending(kv => kv.Key.Length))
                {
                    var pattern = (char.IsLetterOrDigit(token[0]) ? @"(?<![\p{L}\p{N}])" : "") + Regex.Escape(token) +
                                  (char.IsLetterOrDigit(token[^1]) ? @"(?![\p{L}\p{N}])" : "");
                    // Restorable only when the package-wide pass would not remove it again (short or single name parts).
                    var restorable = token.Length < 4 ||
                                     replacement == "[patient]" && !token.Contains(' ', StringComparison.Ordinal) && !token.Contains(',', StringComparison.Ordinal);
                    var kind = replacement == "[patient]" ? (restorable ? DeidRedactionKind.PatientNamePart : DeidRedactionKind.KnownIdentifier)
                        : replacement.StartsWith("OP-", StringComparison.Ordinal) ? (restorable ? DeidRedactionKind.Operator : DeidRedactionKind.KnownIdentifier)
                        : DeidRedactionKind.KnownIdentifier;
                    foreach (Match m in Regex.Matches(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                        Offer(m.Index, m.Length, replacement, kind, restorable && kind != DeidRedactionKind.KnownIdentifier);
                }
                foreach (Match m in MrnLike.Matches(text)) Offer(m.Index, m.Length, "[MRN removed]", DeidRedactionKind.MrnPattern, true);
                foreach (Match m in IsoDate.Matches(text)) Offer(m.Index, m.Length, Date(m.Value) ?? Removed, DeidRedactionKind.Date, false);
                foreach (Match m in LongNumber.Matches(text)) Offer(m.Index, m.Length, "[number removed]", DeidRedactionKind.LongNumber, true);

                var segments = new List<DeidSegment>();
                var at = 0;
                foreach (var s in spans.OrderBy(s => s.Start))
                {
                    if (s.Start > at) segments.Add(new DeidSegment(text[at..s.Start]));
                    segments.Add(new DeidSegment(text.Substring(s.Start, s.Length), s.Replacement, s.Kind, s.CanRestore));
                    at = s.Start + s.Length;
                }
                if (at < text.Length) segments.Add(new DeidSegment(text[at..]));
                return segments;
            }

            /// <summary>Removes the long identifiers (accession, MRN, encounter, DOB, full names) anywhere in a package file.</summary>
            public string ScrubKnown(string content) => ScrubTokens(content, all: false);

            /// <summary>JSON from an analysis snapshot with known identifiers replaced, or null.</summary>
            public JsonNode? Json(string? json)
            {
                if (string.IsNullOrWhiteSpace(json)) return null;
                try
                {
                    return JsonNode.Parse(ScrubTokens(json, all: false));
                }
                catch (JsonException)
                {
                    return JsonValue.Create(Removed);
                }
            }

            private string ScrubTokens(string text, bool all)
            {
                var result = text;
                // Longest first, so "Smith, Jane" is replaced before "Smith".
                foreach (var (token, replacement) in _tokens.OrderByDescending(kv => kv.Key.Length))
                {
                    if (!all && token.Length < 4) continue;
                    if (!all && replacement == "[patient]" && !token.Contains(' ', StringComparison.Ordinal) && !token.Contains(',', StringComparison.Ordinal))
                        continue; // single name parts only inside free text
                    var pattern = (char.IsLetterOrDigit(token[0]) ? @"(?<![\p{L}\p{N}])" : "") + Regex.Escape(token) +
                                  (char.IsLetterOrDigit(token[^1]) ? @"(?![\p{L}\p{N}])" : "");
                    result = Regex.Replace(result, pattern, replacement.Replace("$", "$$", StringComparison.Ordinal),
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                }
                return result;
            }
        }
    }
}

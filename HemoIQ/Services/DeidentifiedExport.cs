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
            var cases = SelectCases(db, options);
            var ctx = new Context(options.DateMode, RandomNumberGenerator.GetInt32(30, 3651));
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
                        ["label"] = ctx.FreeText(run.Label),
                        ["created"] = ctx.Date(run.CreatedDate),
                        ["reactions"] = reactions,
                    });
                }

                var analysis = new JsonObject
                {
                    ["suspected"] = new JsonArray(db.GetSpecimenAntibodies(s.AccessionNumber)
                        .Select(a => (JsonNode)new JsonObject { ["antibody"] = a.Antibody, ["probability"] = Math.Round(a.Probability, 4) }).ToArray()),
                    ["ruledOut"] = new JsonArray(db.GetSpecimenRuleouts(s.AccessionNumber)
                        .Select(r => (JsonNode)new JsonObject { ["antibody"] = r.Antibody, ["ruleoutCount"] = r.RuleoutCount, ["note"] = ctx.FreeText(r.Note) }).ToArray()),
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
                        ["additionalTesting"] = new JsonArray(snapshot.AdditionalTesting.Select(t => (JsonNode?)ctx.FreeText(t)).ToArray()),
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
                        ["bloodBankComments"] = ctx.FreeText(patient.BloodBankComments, comment: true),
                        ["transfusionRequirements"] = ctx.FreeText(patient.TransfusionRequirements, comment: true),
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
                    ["notes"] = ctx.FreeText(s.Notes, comment: true),
                    ["panels"] = new JsonArray(linked.Select(p => (JsonNode?)ctx.PanelCode(p.PanelId)).ToArray()),
                    ["runs"] = runNodes,
                    ["analysis"] = analysis,
                    ["finalIdentification"] = new JsonObject
                    {
                        ["antibodies"] = s.FinalAntibodies,
                        ["comment"] = ctx.FreeText(s.FinalComment, comment: true),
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
                    ctx.FreeText(s.FinalComment) ?? "",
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
                        ["specialTypes"] = ctx.FreeText(cell.SpecialTypes),
                        ["antigens"] = antigens,
                    });
                    cellRows.Add(new[] { ctx.PanelCode(id), cell.CellNumber, cell.RhPhenotype ?? "" }
                        .Concat(AntigenConstants.Antigens.Select(ag => cell.Antigens.GetValueOrDefault(ag) ?? "")).ToArray());
                }
                panelNodes.Add(new JsonObject
                {
                    ["panel"] = ctx.PanelCode(id),
                    ["name"] = ctx.FreeText(panel.Name),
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
        private sealed class Context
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

            public Context(DeidDateMode mode, int shiftDays)
            {
                _mode = mode;
                ShiftDays = shiftDays;
            }

            public int ShiftDays { get; }
            public int FreeTextFields { get; private set; }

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

            /// <summary>Free text with known identifiers, MRN-like and long numbers removed and dates shifted.</summary>
            public string? FreeText(string? text, bool comment = false)
            {
                if (string.IsNullOrWhiteSpace(text)) return string.IsNullOrEmpty(text) ? null : text;
                if (comment) FreeTextFields++;
                var t = ScrubTokens(text, all: true);
                t = MrnLike.Replace(t, "[MRN removed]");
                t = IsoDate.Replace(t, m => Date(m.Value) ?? Removed);
                t = LongNumber.Replace(t, "[number removed]");
                return t;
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

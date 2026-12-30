using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    public sealed class PreferenceChange
    {
        public string Name { get; init; } = string.Empty;
        public string Before { get; init; } = string.Empty;
        public string After { get; init; } = string.Empty;
        internal Action<LabSettings> Set { get; init; } = _ => { };
    }

    public sealed class PreferencePreview
    {
        public List<PreferenceChange> Changes { get; } = new();
        /// <summary>Settings in the file that are out of range or the wrong type, with the reason. They are not applied.</summary>
        public List<string> Refused { get; } = new();
        /// <summary>Names in the file this version does not transfer (for example per-workstation display settings).</summary>
        public List<string> Ignored { get; } = new();
        public int Unchanged { get; set; }
    }

    /// <summary>
    /// Copies the laboratory-wide Preferences (lab name, analysis rule settings, specimen and
    /// transfusion windows, review and turnaround settings, extra phases) between
    /// installations as JSON. Per-workstation settings (Worklist filters, default initials,
    /// display toggles, database size) are not transferred. Import is preview first, then an
    /// explicit apply. Out-of-range values are refused, never clamped silently.
    /// </summary>
    public static class PreferenceTransfer
    {
        public const string Format = "hemoiq-preferences";
        public const int Version = 1;

        /// <summary>The re-authentication setting: only an Administrator may change it, also by import.</summary>
        public const string ReauthenticationSetting = "requireReauthentication";

        private sealed record Spec(string Name, Func<LabSettings, object> Get, Func<JsonNode, LabSettings, string?> TrySet);

        private static Spec Int(string name, int min, int max, Func<LabSettings, int> get, Action<LabSettings, int> set) =>
            new(name, s => get(s), (node, s) =>
            {
                if (node is not JsonValue v || !v.TryGetValue<int>(out var n)) return "must be a whole number";
                if (n < min || n > max) return $"{n} is outside {min}–{max}";
                set(s, n);
                return null;
            });

        private static Spec Bool(string name, Func<LabSettings, bool> get, Action<LabSettings, bool> set) =>
            new(name, s => get(s), (node, s) =>
            {
                if (node is not JsonValue v || !v.TryGetValue<bool>(out var b)) return "must be true or false";
                set(s, b);
                return null;
            });

        private static Spec Text(string name, int maxLength, Func<LabSettings, string> get, Action<LabSettings, string> set,
            Func<string, string?>? check = null) =>
            new(name, s => get(s), (node, s) =>
            {
                if (node is not JsonValue v || !v.TryGetValue<string>(out var t)) return "must be text";
                t = t.Trim();
                if (t.Length > maxLength) return $"is longer than {maxLength} characters";
                if (check?.Invoke(t) is string problem) return problem;
                set(s, t);
                return null;
            });

        private static readonly Spec[] Specs =
        {
            Text("labName", 120, s => s.LabName, (s, v) => s.LabName = v, v => v.Length == 0 ? "cannot be blank" : null),
            Text("department", 120, s => s.Department, (s, v) => s.Department = v),
            new("probabilityThreshold", s => s.ProbabilityThreshold, (node, s) =>
            {
                if (node is not JsonValue v || !v.TryGetValue<double>(out var d)) return "must be a number";
                if (d < 0.3 || d > 0.95) return $"{d.ToString(CultureInfo.InvariantCulture)} is outside 0.3–0.95";
                s.ProbabilityThreshold = d;
                return null;
            }),
            Int("identificationCellCount", 1, 3, s => s.IdentificationCellCount, (s, v) => s.IdentificationCellCount = v),
            Int("acsRuleoutCount", 1, 5, s => s.AcsRuleoutCount, (s, v) => s.AcsRuleoutCount = v),
            Text("acsAdditionalAntigens", 400, s => s.AcsAdditionalAntigens, (s, v) =>
            {
                AntigenConstants.TryParseAcsAdditions(v, out var normalized, out _);
                s.AcsAdditionalAntigens = normalized;
            }, v => AntigenConstants.TryParseAcsAdditions(v, out _, out var problem) ? null : problem),
            Int("separationCellCount", 0, 5, s => s.SeparationCellCount, (s, v) => s.SeparationCellCount = v),
            Int("defaultMinRuleoutCount", 1, 5, s => s.DefaultMinRuleoutCount, (s, v) => s.DefaultMinRuleoutCount = v),
            Text("defaultSpecimenType", 40,s => s.DefaultSpecimenType, (s, v) => s.DefaultSpecimenType = v,
                v => v is "serum" or "plasma" or "eluate" ? null : "must be serum, plasma or eluate"),
            Int("expirationWarningDays", 1, 90, s => s.ExpirationWarningDays, (s, v) => s.ExpirationWarningDays = v),
            Int("defaultSpecimenDatingDays", 0, 14, s => s.DefaultSpecimenDatingDays, (s, v) => s.DefaultSpecimenDatingDays = v),
            Int("recentTransfusionWindowDays", 1, 365, s => s.RecentTransfusionWindowDays, (s, v) => s.RecentTransfusionWindowDays = v),
            Bool("requireSupervisorReview", s => s.RequireSupervisorReview, (s, v) => s.RequireSupervisorReview = v),
            Int("turnaroundThresholdDays", 1, 60, s => s.TurnaroundThresholdDays, (s, v) => s.TurnaroundThresholdDays = v),
            Int("datingTransfusionLookbackDays", 1, 365, s => s.DatingTransfusionLookbackDays, (s, v) => s.DatingTransfusionLookbackDays = v),
            Int("rhigPassiveWindowDays", 1, 365, s => s.RhigPassiveWindowDays, (s, v) => s.RhigPassiveWindowDays = v),
            // Clinical workflow (round 2 #15, #16, #18, #19).
            Bool("requireGridReview", s => s.RequireGridReview, (s, v) => s.RequireGridReview = v),
            Int("untransfusedSpecimenValidityDays", 0, LabSettings.MaxSpecimenValidityDays, s => s.UntransfusedSpecimenValidityDays, (s, v) => s.UntransfusedSpecimenValidityDays = v),
            Int("criticalCallLookbackDays", 0, LabSettings.MaxCriticalCallLookbackDays, s => s.CriticalCallLookbackDays, (s, v) => s.CriticalCallLookbackDays = v),
            Text("evanescentAntibodies", 200, s => s.EvanescentAntibodies, (s, v) => s.EvanescentAntibodies = LabSettings.NormalizeEvanescent(v),
                LabSettings.EvanescentProblem),
            Int("sessionLockMinutes", 0, InactivityLock.MaxMinutes, s => s.SessionLockMinutes, (s, v) => s.SessionLockMinutes = v),
            Bool("sessionLockLocksWindows", s => s.SessionLockLocksWindows, (s, v) => s.SessionLockLocksWindows = v),
            Int("liveRefreshSeconds", 0, LiveRefresh.MaxSeconds, s => s.LiveRefreshSeconds, (s, v) => s.LiveRefreshSeconds = LiveRefresh.ClampSeconds(v)),
            Text("extraPhases", 400, s => s.ExtraPhases, (s, v) => s.ExtraPhases = ExtraPhaseParser.NormalizeList(v)),
            Bool(ReauthenticationSetting, s => s.RequireReauthentication, (s, v) => s.RequireReauthentication = v),
            Int("backupIntervalHours", 0, LabSettings.MaxBackupIntervalHours, s => s.BackupIntervalHours, (s, v) => s.BackupIntervalHours = v),
            Int("backupKeepCount", 1, LabSettings.MaxBackupKeepCount, s => s.BackupKeepCount, (s, v) => s.BackupKeepCount = v),
            // Report template (#37). The logo is a file on this workstation and is not transferred.
            Text("reportAddress", ReportTemplate.MaxAddressLength, s => s.ReportAddress, (s, v) => s.ReportAddress = v),
            Text("reportAccreditation", ReportTemplate.MaxAccreditationLength, s => s.ReportAccreditation, (s, v) => s.ReportAccreditation = v),
            Text("reportPhone", ReportTemplate.MaxPhoneLength, s => s.ReportPhone, (s, v) => s.ReportPhone = v),
            Text("reportFooter", ReportTemplate.MaxFooterLength, s => s.ReportFooter, (s, v) => s.ReportFooter = v),
            Text("reportSections", 300, s => s.ReportSections,
                (s, v) => s.ReportSections = ReportTemplate.Format(ReportTemplate.Parse(v)),
                v => ReportTemplate.TryParse(v, out _, out var problem) ? null : problem),
            Text("lisOutboundFolder", 260, s => s.LisOutboundFolder, (s, v) => s.LisOutboundFolder = v),
            Text("lisSendingApplication", Lis.Hl7Settings.MaxNameLength, s => s.LisSendingApplication, (s, v) => s.LisSendingApplication = v,
                v => v.Length == 0 ? "cannot be blank" : Lis.Hl7Settings.CleanName(v, "") != v ? "must not contain | ^ ~ \\ &" : null),
            Text("lisSendingFacility", Lis.Hl7Settings.MaxNameLength, s => s.LisSendingFacility, (s, v) => s.LisSendingFacility = v,
                v => Lis.Hl7Settings.CleanName(v, "") != v ? "must not contain | ^ ~ \\ &" : null),
            Text("lisReceivingApplication", Lis.Hl7Settings.MaxNameLength, s => s.LisReceivingApplication, (s, v) => s.LisReceivingApplication = v,
                v => Lis.Hl7Settings.CleanName(v, "") != v ? "must not contain | ^ ~ \\ &" : null),
            Text("lisReceivingFacility", Lis.Hl7Settings.MaxNameLength, s => s.LisReceivingFacility, (s, v) => s.LisReceivingFacility = v,
                v => Lis.Hl7Settings.CleanName(v, "") != v ? "must not contain | ^ ~ \\ &" : null),
            Text("lisProcessingId", 1, s => s.LisProcessingId, (s, v) => s.LisProcessingId = v,
                v => v is "P" or "T" ? null : "must be P (production) or T (training)"),
            Text("lisEncoding", 5, s => s.LisEncoding, (s, v) => s.LisEncoding = v,
                v => v is "UTF-8" or "ASCII" ? null : "must be UTF-8 or ASCII"),
            Text("lisInboundFolder", 260, s => s.LisInboundFolder, (s, v) => s.LisInboundFolder = v),
            Bool("lisFhirExport", s => s.LisFhirExport, (s, v) => s.LisFhirExport = v),
            Text("nightlyExportFolder", 260, s => s.NightlyExportFolder, (s, v) => s.NightlyExportFolder = v),
            Int("nightlyExportHour", 0, 23, s => s.NightlyExportHour, (s, v) => s.NightlyExportHour = v),
            Text("deidAllowList", LabSettings.MaxDeidAllowListLength, s => s.DeidAllowList, (s, v) => s.DeidAllowList = v),
            Bool("checkForUpdatesAtStartup", s => s.CheckForUpdatesAtStartup, (s, v) => s.CheckForUpdatesAtStartup = v),
            Text("updateManifestUrl", 400, s => s.UpdateManifestUrl, (s, v) => s.UpdateManifestUrl = v,
                v => Updates.UpdateCheckService.IsAcceptableManifestUrl(v) ? null : "must be an https address without a query string"),
            Text("criticalTiters", 400, s => s.CriticalTiters,
                (s, v) => s.CriticalTiters = CriticalTiterTable.From(v).Format(),
                v => CriticalTiterTable.TryParse(v, out _, out var problem) ? null : problem),
            Text("prenatalFollowUpBelowCritical", LabSettings.MaxFollowUpLength, s => s.PrenatalFollowUpBelowCritical,
                (s, v) => s.PrenatalFollowUpBelowCritical = v, v => v.Length == 0 ? "cannot be blank" : null),
            Text("prenatalFollowUpAtCritical", LabSettings.MaxFollowUpLength, s => s.PrenatalFollowUpAtCritical,
                (s, v) => s.PrenatalFollowUpAtCritical = v, v => v.Length == 0 ? "cannot be blank" : null),
            Text("reactionGradeScale", 200, s => s.ReactionGradeScale, (s, v) => s.ReactionGradeScale = v,
                v => GradeScale.TryCreate(v, null, null, out _, out var p) ? null : string.Join(" ", p)),
            new("reactionGradeSynonyms", s => s.ReactionGradeSynonyms, (node, s) =>
            {
                if (node is not JsonValue v || !v.TryGetValue<string>(out var t)) return "must be text";
                t = t.Trim();
                if (t.Length > 400) return "is longer than 400 characters";
                // Synonyms are checked against the grade scale they will be used with.
                if (!GradeScale.TryCreate(s.ReactionGradeScale, t, null, out _, out var p)) return string.Join(" ", p);
                s.ReactionGradeSynonyms = t;
                return null;
            }),
            Text("methodNames", 600, s => s.MethodNames, (s, v) => s.MethodNames = v,
                v => Services.MethodNames.TryCreate(v, out _, out var p) ? null : string.Join(" ", p)),
            Int("likelihoodFalsePositivePercent", 1, 20, s => s.LikelihoodFalsePositivePercent, (s, v) => s.LikelihoodFalsePositivePercent = v),
            Int("likelihoodFalseNegativePercent", 1, 30, s => s.LikelihoodFalseNegativePercent, (s, v) => s.LikelihoodFalseNegativePercent = v),
            Int("likelihoodHeterozygousFalseNegativePercent", 1, 50, s => s.LikelihoodHeterozygousFalseNegativePercent, (s, v) => s.LikelihoodHeterozygousFalseNegativePercent = v),
            // Round 3 evidence foundations (#3, #9, #18, #22).
            Text("identificationRuleMode", 10, s => s.IdentificationRuleMode, (s, v) => s.IdentificationRuleMode = v,
                v => Array.IndexOf(LabSettings.IdentificationRuleModes, v) >= 0 ? null : "must be 3+3, Fisher or Either"),
            Int("ruleoutExcludedCellCount", 1, 5, s => s.RuleoutExcludedCellCount, (s, v) => s.RuleoutExcludedCellCount = v),
            Text("weakBatchMode", 10, s => s.WeakBatchMode, (s, v) => s.WeakBatchMode = v,
                v => Array.IndexOf(LabSettings.WeakBatchModes, v) >= 0 ? null : "must be Auto, On or Off"),
            Int("weakBatchHeterozygousFalseNegativePercent", 1, 80, s => s.WeakBatchHeterozygousFalseNegativePercent, (s, v) => s.WeakBatchHeterozygousFalseNegativePercent = v),
            Text("antibodyPriorOverrides", LabSettings.MaxAntibodyPriorOverridesLength, s => s.AntibodyPriorOverrides,
                (s, v) => s.AntibodyPriorOverrides = Analysis.AntibodyPrevalenceModel.Normalize(v),
                v => Analysis.AntibodyPrevalenceModel.TryParseOverrides(v, out _, out var problem) ? null : problem),
            Bool("interferenceSetAsideCold", s => s.InterferenceSetAsideCold, (s, v) => s.InterferenceSetAsideCold = v),
            Bool("interferenceSetAsideHtla", s => s.InterferenceSetAsideHtla, (s, v) => s.InterferenceSetAsideHtla = v),
            Bool("interferenceSetAsideRouleaux", s => s.InterferenceSetAsideRouleaux, (s, v) => s.InterferenceSetAsideRouleaux = v),
            Bool("interferenceDttScoring", s => s.InterferenceDttScoring, (s, v) => s.InterferenceDttScoring = v),
            Bool("interferenceSetAsideAntiCd38Baseline", s => s.InterferenceSetAsideAntiCd38Baseline, (s, v) => s.InterferenceSetAsideAntiCd38Baseline = v),
            Int("reconsiderationLikelihoodRatio", 0, LabSettings.MaxReconsiderationLikelihoodRatio, s => s.ReconsiderationLikelihoodRatio, (s, v) => s.ReconsiderationLikelihoodRatio = v),
            Int("reconsiderationSingleCellLikelihoodRatio", 0, LabSettings.MaxReconsiderationLikelihoodRatio, s => s.ReconsiderationSingleCellLikelihoodRatio, (s, v) => s.ReconsiderationSingleCellLikelihoodRatio = v),
            // Combinations and masked antibodies (round 3 #10, #11, #13).
            Bool("solverConsidersRuledOut", s => s.SolverConsidersRuledOut, (s, v) => s.SolverConsidersRuledOut = v),
            Bool("solverStrengthUnmasking", s => s.SolverStrengthUnmasking, (s, v) => s.SolverStrengthUnmasking = v),
            Int("solverCombinationBoostGrades", 0, 2, s => s.SolverCombinationBoostGrades, (s, v) => s.SolverCombinationBoostGrades = v),
        };

        /// <summary>
        /// Refuses a previewed grade-scale change that would drop a grade used in saved reactions
        /// (<paramref name="gradesInUse"/>, from <see cref="DatabaseService.GetGradesInUse"/>).
        /// </summary>
        public static void CheckGradesInUse(PreferencePreview preview, LabSettings current, IEnumerable<string> gradesInUse)
        {
            var change = preview.Changes.FirstOrDefault(c => c.Name == "reactionGradeScale");
            if (change == null) return;
            var trial = Copy(current);
            change.Set(trial);
            if (GradeScale.TryCreate(trial.ReactionGradeScale, null, gradesInUse, out _, out var problems)) return;
            preview.Changes.Remove(change);
            preview.Refused.Add($"reactionGradeScale: {string.Join(" ", problems)}.");
        }

        public static string Export(LabSettings settings, DateTime now)
        {
            var values = new JsonObject();
            foreach (var spec in Specs)
                values[spec.Name] = spec.Get(settings) switch
                {
                    int i => JsonValue.Create(i),
                    double d => JsonValue.Create(d),
                    bool b => JsonValue.Create(b),
                    var o => JsonValue.Create(Convert.ToString(o, CultureInfo.InvariantCulture)),
                };
            var root = new JsonObject
            {
                ["format"] = Format,
                ["version"] = Version,
                ["exportedAt"] = now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                ["settings"] = values,
            };
            return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }

        /// <summary>Reads a Preferences file and lists the changes against <paramref name="current"/>. Writes nothing.</summary>
        public static PreferencePreview Preview(string json, LabSettings current)
        {
            JsonNode? root;
            try { root = JsonNode.Parse(json); }
            catch (JsonException ex) { throw new ArgumentException("The file is not valid JSON: " + ex.Message); }
            if (root is not JsonObject obj || (string?)obj["format"] != Format)
                throw new ArgumentException($"The file is not a HemoIQ Preferences export (expected format \"{Format}\").");
            if (obj["version"] is JsonValue ver && ver.TryGetValue<int>(out var version) && version > Version)
                throw new ArgumentException($"The file is Preferences export version {version}; this version of HemoIQ reads version {Version} or earlier.");
            if (obj["settings"] is not JsonObject values)
                throw new ArgumentException("The file has no settings.");

            var preview = new PreferencePreview();
            foreach (var (name, node) in values)
            {
                var spec = Specs.FirstOrDefault(s => s.Name == name);
                if (spec == null) { preview.Ignored.Add(name); continue; }
                var trial = Copy(current);
                var problem = node == null ? "has no value" : spec.TrySet(node, trial);
                if (problem != null)
                {
                    preview.Refused.Add($"{name}: {problem}.");
                    continue;
                }
                var before = Show(spec.Get(current));
                var after = Show(spec.Get(trial));
                if (before == after) { preview.Unchanged++; continue; }
                var captured = node!.DeepClone(); // a null node was refused above
                preview.Changes.Add(new PreferenceChange
                {
                    Name = name, Before = before, After = after,
                    Set = s => spec.TrySet(captured, s),
                });
            }
            return preview;
        }

        /// <summary>
        /// Applies the previewed changes to <paramref name="settings"/> and audits them. Analysis
        /// settings that change are audited as update_settings, so open analyses become stale exactly
        /// as after a Preferences edit; every import is also audited as import_preferences with all
        /// changed values. Needs the Preferences permission once users are registered.
        /// </summary>
        public static void Apply(DatabaseService db, LabSettings settings, PreferencePreview preview, string? fileName)
        {
            AccessControl.Demand(db, Permission.ConfigurePreferences);
            if (preview.Changes.Count == 0) return;
            if (preview.Changes.Any(c => c.Name == ReauthenticationSetting))
                AccessControl.DemandAdministrator(db, "change whether a Windows password is required to confirm and review identifications");
            var clinicalBefore = settings.ClinicalSettingsJson();
            var templateBefore = ReportTemplate.SnapshotJson(settings);
            var before = preview.Changes.ToDictionary(c => c.Name, c => c.Before);
            foreach (var change in preview.Changes) change.Set(settings);
            var clinicalAfter = settings.ClinicalSettingsJson();
            if (clinicalBefore != clinicalAfter)
                db.AppendAudit("update_settings", "settings", "lab", "Imported from " + (fileName ?? "a Preferences file"),
                    clinicalBefore, clinicalAfter);
            var templateAfter = ReportTemplate.SnapshotJson(settings);
            if (templateBefore != templateAfter)
                db.AppendAudit(ReportTemplate.AuditAction, "settings", "report_template",
                    "Imported from " + (fileName ?? "a Preferences file") + "; layout " + ReportTemplate.Version(settings),
                    templateBefore, templateAfter);
            db.AppendAudit("import_preferences", "settings", "lab", fileName,
                JsonSerializer.Serialize(before), JsonSerializer.Serialize(preview.Changes.ToDictionary(c => c.Name, c => c.After)));
        }

        public static string Summarize(PreferencePreview p)
        {
            var lines = new List<string>
            {
                $"{p.Changes.Count} to change, {p.Unchanged} unchanged, {p.Refused.Count} refused, {p.Ignored.Count} not transferred.",
            };
            lines.AddRange(p.Changes.Select(c => $"Change {c.Name}: {c.Before} → {c.After}"));
            lines.AddRange(p.Refused.Select(r => "Refused " + r));
            if (p.Ignored.Count > 0) lines.Add("Not transferred: " + string.Join(", ", p.Ignored));
            return string.Join(Environment.NewLine, lines);
        }

        private static string Show(object value) => value switch
        {
            double d => d.ToString("0.###", CultureInfo.InvariantCulture),
            bool b => b ? "yes" : "no",
            string s => s.Length == 0 ? "(blank)" : s,
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
        };

        private static LabSettings Copy(LabSettings s) =>
            JsonSerializer.Deserialize<LabSettings>(JsonSerializer.Serialize(s))!;
    }
}

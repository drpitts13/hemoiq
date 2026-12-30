using System;
using System.Text.Json;

namespace HemoIQ.Models
{
    public class LabSettings
    {
        public string LabName { get; set; } = "Immunohematology Laboratory";
        public string Department { get; set; } = "";
        public double ProbabilityThreshold { get; set; } = 0.5;
        public int IdentificationCellCount { get; set; } = 3;
        public int AcsRuleoutCount { get; set; } = 3;
        /// <summary>
        /// Antigens added to the fixed ACS core (<see cref="AntigenConstants.AcsCoreAntigens"/>): an antibody
        /// to each must also be ruled out before All Clinically Significant Antibodies Ruled Out is suggested.
        /// </summary>
        public string AcsAdditionalAntigens { get; set; } = AntigenConstants.AcsDefaultAdditionalAntigens;

        /// <summary>Every antigen the ACS result covers under these settings.</summary>
        public System.Collections.Generic.IReadOnlyList<string> AcsAntigenList() =>
            AntigenConstants.AcsAntigens(AcsAdditionalAntigens);
        /// <summary>
        /// Suggested multiple-antibody criterion: reactive cells each called antibody needs that are
        /// negative for every other called antigen. 0 turns the check off.
        /// </summary>
        public int SeparationCellCount { get; set; } = 1;
        /// <summary>
        /// Default number of qualifying antigen-positive nonreactive cells
        /// required to rule out an antibody when no per-antibody rule exists.
        /// 1 preserves historical behavior.
        /// </summary>
        public int DefaultMinRuleoutCount { get; set; } = 1;
        public string DefaultSpecimenType { get; set; } = "serum";
        public bool ShowInactiveByDefault { get; set; }
        public bool HideRuledOutAntigenColumns { get; set; }
        /// <summary>
        /// When true, the reaction antigram groups columns by blood-group system
        /// and marks homozygous antigen-positive cells as ++. Display only.
        /// </summary>
        public bool ShowAntigramDosage { get; set; }
        public string DefaultIdentifiedBy { get; set; } = "";
        public int ExpirationWarningDays { get; set; } = 14;
        public int DefaultSpecimenDatingDays { get; set; } = 3;
        /// <summary>
        /// A transfusion this many days or fewer before the specimen makes
        /// serologic patient typing uninterpretable (possible donor cells).
        /// </summary>
        public int RecentTransfusionWindowDays { get; set; } = 90;
        /// <summary>
        /// When true, a confirmed identification counts as Completed only
        /// after a second person records a supervisor review.
        /// </summary>
        public bool RequireSupervisorReview { get; set; }
        /// <summary>Open investigations older than this many days are listed as overdue on Analytics.</summary>
        public int TurnaroundThresholdDays { get; set; } = 3;
        /// <summary>
        /// A transfusion this many days or fewer before collection limits specimen dating
        /// to collection + <see cref="DefaultSpecimenDatingDays"/>.
        /// </summary>
        public int DatingTransfusionLookbackDays { get; set; } = 90;
        /// <summary>Anti-D within this many days of RhIG is flagged as possibly passive.</summary>
        public int RhigPassiveWindowDays { get; set; } = 84;
        public int MaxDatabaseSizeMb { get; set; } = 500;
        /// <summary>
        /// Minutes without keyboard or mouse input before HemoIQ hides patient data behind a lock
        /// screen (0 = never, up to 240). A HIPAA workstation safeguard.
        /// </summary>
        public int SessionLockMinutes { get; set; }
        /// <summary>
        /// Shared SQL Server database (#21): seconds between checks for changes made at other workstations
        /// (0 = off, 5–600, default 15). No effect on a SQLite database, which one workstation uses.
        /// </summary>
        public int LiveRefreshSeconds { get; set; } = Services.LiveRefresh.DefaultSeconds;
        /// <summary>When the session locks, lock Windows too, so unlocking needs the Windows password.</summary>
        public bool SessionLockLocksWindows { get; set; }
        public bool WorklistShowIncomplete { get; set; } = true;
        public bool WorklistShowStale { get; set; } = true;
        public bool WorklistShowExpiring { get; set; } = true;
        public bool WorklistShowExpired { get; set; } = true;
        /// <summary>Review items: overdue testing, supervisor review, rule problems, reagent and typing checks.</summary>
        public bool WorklistShowReview { get; set; } = true;
        public bool IntendedUseAcknowledged { get; set; }
        /// <summary>
        /// Comma-separated extra reaction phases (e.g. RT, PEG, Gel, Solid,
        /// Dil1–Dil128). Empty keeps the classic IS / 37°C / AHG / CC grid.
        /// Gel, Solid, and PEG are IAT-like evidence. Dilution columns are
        /// titer endpoints only, not a diagnosis.
        /// </summary>
        public string ExtraPhases { get; set; } = "";

        /// <summary>
        /// When true, Confirm ID and the supervisor review ask for the signed-in user's Windows
        /// password first (#14). Only an Administrator may change it; changes are audited.
        /// </summary>
        public bool RequireReauthentication { get; set; }

        /// <summary>Folder for automatic and manual backups; blank = AppData\HemoIQ\backups (#18).</summary>
        public string BackupFolder { get; set; } = "";

        /// <summary>Hours between automatic backups: 0 = off, 24 = daily (1–168).</summary>
        public int BackupIntervalHours { get; set; } = 24;

        /// <summary>Backups to keep in the backup folder; older ones are deleted after a verified backup (1–365).</summary>
        public int BackupKeepCount { get; set; } = 14;

        public const int MaxBackupIntervalHours = 168;
        public const int MaxBackupKeepCount = 365;
        /// <summary>Select the Home tab when HemoIQ starts (per workstation; not transferred).</summary>
        public bool OpenHomeOnStartup { get; set; } = true;

        // ── Report template (#37); see ReportTemplate ──
        /// <summary>Address printed under the lab name on reports (one or more lines).</summary>
        public string ReportAddress { get; set; } = "";
        /// <summary>CLIA or accreditation number printed in the report header.</summary>
        public string ReportAccreditation { get; set; } = "";
        public string ReportPhone { get; set; } = "";
        /// <summary>Footer text printed at the end of the report and at the bottom of each PDF page.</summary>
        public string ReportFooter { get; set; } = "";
        /// <summary>Section order, with a leading minus for a section not printed (<see cref="ReportTemplate.Format"/>).</summary>
        public string ReportSections { get; set; } = ReportTemplate.DefaultSectionsText;
        /// <summary>Logo image file name in the data folder (copied there from Preferences), or blank. Per workstation.</summary>
        public string ReportLogoFile { get; set; } = "";

        /// <summary>
        /// Folder an interface engine watches for HL7 v2.5 ORU^R01 result messages (the final
        /// identification). Blank turns LIS export off. See <see cref="Services.Lis.LisExportService"/>.
        /// </summary>
        public string LisOutboundFolder { get; set; } = "";
        /// <summary>MSH-3 sending application.</summary>
        public string LisSendingApplication { get; set; } = "HemoIQ";
        /// <summary>MSH-4 sending facility.</summary>
        public string LisSendingFacility { get; set; } = "";
        /// <summary>MSH-5 receiving application.</summary>
        public string LisReceivingApplication { get; set; } = "";
        /// <summary>MSH-6 receiving facility.</summary>
        public string LisReceivingFacility { get; set; } = "";
        /// <summary>MSH-11 processing id: P (production) or T (training/test).</summary>
        public string LisProcessingId { get; set; } = "P";
        /// <summary>Character set of the message file: UTF-8 or ASCII.</summary>
        public string LisEncoding { get; set; } = "UTF-8";
        /// <summary>
        /// Folder the interface engine drops HL7 ADT and ORM/OML messages into (#26). Blank turns inbound
        /// off. See <see cref="Services.Lis.Hl7InboundService"/>.
        /// </summary>
        public string LisInboundFolder { get; set; } = "";
        /// <summary>Also write a FHIR R4 DiagnosticReport bundle (.json) beside each HL7 result message (#27).</summary>
        public bool LisFhirExport { get; set; }
        /// <summary>Folder for the nightly CSV export of the previous day (#33). Blank turns it off.</summary>
        public string NightlyExportFolder { get; set; } = "";
        /// <summary>Hour of the day (0-23) after which the nightly export of the previous day runs.</summary>
        public int NightlyExportHour { get; set; } = 2;
        /// <summary>
        /// Lab allow-list for de-identification (#32): words that are never removed automatically as
        /// patient or operator name parts (for example Kell, Lewis, Duffy), one per line or comma-separated.
        /// </summary>
        public string DeidAllowList { get; set; } = "";
        public const int MaxDeidAllowListLength = 2000;

        /// <summary>When true, look for a newer signed release at most once a day at startup. Never downloads or installs.</summary>
        public bool CheckForUpdatesAtStartup { get; set; }
        /// <summary>HTTPS address of release-manifest.json; its detached signature is the same address + ".sig".</summary>
        public string UpdateManifestUrl { get; set; } = Services.Updates.UpdateCheckService.DefaultManifestUrl;
        /// <summary>When the last automatic update check ran (UTC, ISO 8601). Bookkeeping, not a preference.</summary>
        public string? LastUpdateCheckUtc { get; set; }

        /// <summary>
        /// Critical titer per antibody, "anti-D=16; anti-K=8" (see <see cref="Services.CriticalTiterTable"/>).
        /// A titer at or above it raises a Worklist alert and a specimen banner. Antibodies not listed have none.
        /// </summary>
        public string CriticalTiters { get; set; } = Services.CriticalTiterTable.Default;
        /// <summary>Prenatal assessment follow-up note when the titers are below the critical titer.</summary>
        public string PrenatalFollowUpBelowCritical { get; set; } = DefaultPrenatalFollowUpBelowCritical;
        /// <summary>Prenatal assessment follow-up note when a titer is at or above the critical titer.</summary>
        public string PrenatalFollowUpAtCritical { get; set; } = DefaultPrenatalFollowUpAtCritical;
        /// <summary>Worklist: show the Titer category (critical titers).</summary>
        public bool WorklistShowTiter { get; set; } = true;

        public const string DefaultPrenatalFollowUpBelowCritical =
            "Repeat the antibody titer in 4 weeks (every 2 to 4 weeks after 24 weeks' gestation), per laboratory protocol.";
        public const string DefaultPrenatalFollowUpAtCritical =
            "At or above the critical titer: notify the obstetric provider; fetal assessment (for example MCA Doppler) per protocol.";
        public const int MaxFollowUpLength = 300;

        /// <summary>
        /// Reaction grades offered on the Reactions grid, in order, comma-separated (blank = every built-in
        /// grade). Each is a built-in grade; 0 and NT are always kept. See <see cref="Services.GradeScale"/>.
        /// </summary>
        public string ReactionGradeScale { get; set; } = "";
        /// <summary>Extra words accepted when typing or pasting a grade, "word = grade; …" (e.g. "neg = 0; +/- = w+").</summary>
        public string ReactionGradeSynonyms { get; set; } = "";
        /// <summary>
        /// The lab's names for built-in phases and treatments, "name = key; …" (e.g. "LISS-IAT = AHG").
        /// Display only: grades and runs are stored under the built-in key. See <see cref="Services.MethodNames"/>.
        /// </summary>
        public string MethodNames { get; set; } = "";
        /// <summary>Pop-out antigram window position and size on this workstation, "left,top,width,height" (blank = default).</summary>
        public string AntigramWindowBounds { get; set; } = "";
        /// <summary>Colour theme on this workstation (#31): System, Light, Dark or HighContrast. Per workstation; not transferred.</summary>
        public string Theme { get; set; } = "System";
        /// <summary>User-interface language on this workstation (#40), a culture name such as "en". Per workstation; not transferred.</summary>
        public string UiLanguage { get; set; } = "en";
        /// <summary>Touch mode on this workstation (round 2 #41): 44-pixel hit targets, larger grid cells, a grade picker on tap. Per workstation; not transferred.</summary>
        public bool TouchMode { get; set; }
        /// <summary>Lowest level written to the application log on this workstation (#47): Debug, Information, Warning or Error. Per workstation; not transferred.</summary>
        public string LogLevel { get; set; } = "Information";

        /// <summary>
        /// Error model of the supporting likelihood ratio (Analysis tab), in percent: the chance that an
        /// antigen-negative cell reacts although the antibody is present (1–20).
        /// </summary>
        public int LikelihoodFalsePositivePercent { get; set; } = 2;
        /// <summary>Chance that a full-expression antigen-positive cell does not react with the antibody (1–30).</summary>
        public int LikelihoodFalseNegativePercent { get; set; } = 5;
        /// <summary>Chance that a heterozygous cell of a dosage antigen does not react with the antibody (1–50).</summary>
        public int LikelihoodHeterozygousFalseNegativePercent { get; set; } = 20;

        // ── Evidence foundations (round 3 #3, #9, #18, #22) ───────────────────

        /// <summary>
        /// The identification rule (round 3 #18): "3+3" (N antigen-positive reactive and N antigen-negative
        /// nonreactive cells, N = <see cref="IdentificationCellCount"/>), "Fisher" (one-sided Fisher p ≤ 0.05
        /// on distinct cells, with at least 2 reactive antigen-positive cells), or "Either".
        /// </summary>
        public string IdentificationRuleMode { get; set; } = DefaultIdentificationRuleMode;
        public const string RuleModeCells = "3+3", RuleModeFisher = "Fisher", RuleModeEither = "Either";
        /// <summary>
        /// "Either" (3+3, or Fisher p ≤ 0.05 on distinct cells), chosen by the laboratory owner on 2026-12-30.
        /// On the 416-case study it made 10 more cases correct with none regressing, mostly anti-K and anti-Cw
        /// on panels with only two antigen-positive cells. A lab that wants the classic rule only sets "3+3".
        /// </summary>
        public const string DefaultIdentificationRuleMode = RuleModeEither;
        /// <summary>The method before round 3: settings files and analyses saved without the property used it.</summary>
        public const string LegacyIdentificationRuleMode = RuleModeCells;
        public static readonly string[] IdentificationRuleModes = { RuleModeCells, RuleModeFisher, RuleModeEither };

        /// <summary>
        /// Good-quality full-expression rule-out cells (distinct donors) needed for "Excluded" rather
        /// than "Probably excluded" (round 3 #3), 1–5. The configured rule-out count still decides
        /// whether the antibody is ruled out at all.
        /// </summary>
        public int RuleoutExcludedCellCount { get; set; } = 2;

        /// <summary>
        /// Weak-batch handling (round 3 #9): "Auto" detects a panel whose reactive cells are all weak
        /// (strongest w+ to 1+), "On" treats every analysis as weak, "Off" never does. In a weak batch
        /// heterozygous cells do not count as rule-outs and the likelihood uses
        /// <see cref="WeakBatchHeterozygousFalseNegativePercent"/>.
        /// </summary>
        public string WeakBatchMode { get; set; } = "Auto";
        public static readonly string[] WeakBatchModes = { "Auto", "On", "Off" };
        /// <summary>Chance that a heterozygous cell does not react in a weak batch, in percent (1–80).</summary>
        public int WeakBatchHeterozygousFalseNegativePercent { get; set; } = 50;

        /// <summary>
        /// The lab's own antibody prevalence priors, "anti-Kpa=0.01; anti-Lua=0.002" (round 3 #22). They
        /// replace the embedded table's value for the solver and the likelihood. Blank uses the table.
        /// </summary>
        public string AntibodyPriorOverrides { get; set; } = "";
        public const int MaxAntibodyPriorOverridesLength = 2000;

        /// <summary>
        /// Rule-out reconsideration (round 3 #1): the likelihood ratio, on the cells the best explaining
        /// set leaves unexplained, at which a ruled-out antibody is marked "ruled out, but evidence suggests
        /// a false-negative rule-out" and returns to the suspected list (ten times this for a rule-out
        /// whose strength is Excluded). 0 turns reconsideration off; otherwise 2 to 1,000,000. The default,
        /// 100, is "decisive" on the usual evidence scale, so only strong evidence questions a rule-out.
        /// </summary>
        public int ReconsiderationLikelihoodRatio { get; set; } = DefaultReconsiderationLikelihoodRatio;
        public const int DefaultReconsiderationLikelihoodRatio = 100;
        public const int MaxReconsiderationLikelihoodRatio = 1_000_000;
        /// <summary>
        /// The lower reconsideration ratio for a rule-out that rests on ONE donor cell whose result is of reduced
        /// quality, or which is the only nonreactive antigen-positive cell among at least 5 reactive
        /// antigen-positive cells (a possible reading or clerical error). Never above
        /// <see cref="ReconsiderationLikelihoodRatio"/>; ten times this for an Excluded rule-out. 0 uses
        /// <see cref="ReconsiderationLikelihoodRatio"/> for every rule-out; otherwise 2 to 1,000,000. The default,
        /// 10, is "strong" evidence on the same (Jeffreys) scale on which the main default of 100 is "decisive":
        /// one doubtful cell is weaker evidence against than several concordant ones, so less is needed to
        /// question it. In the study the single-cell rule-outs of present antibodies reach 17:1 and more, and
        /// those of absent antibodies stay below 8:1.
        /// </summary>
        public int ReconsiderationSingleCellLikelihoodRatio { get; set; } = DefaultReconsiderationSingleCellLikelihoodRatio;
        public const int DefaultReconsiderationSingleCellLikelihoodRatio = 10;
        // ── Interference before scoring (round 3 #23–#25) ─────────────────────
        // Each switch decides whether a detected picture changes how rule-outs and scores read the
        // reactions. Off, the picture is still reported and every reaction is read as entered.

        /// <summary>Cold autoantibody: cells reacting only at IS/RT (with a cold-reactive autocontrol) are not read for rule-outs or scores.</summary>
        public bool InterferenceSetAsideCold { get; set; } = true;
        /// <summary>HTLA-like: weak (w+ to 1+) IAT-only reactions, with every cell reactive and the autocontrol nonreactive, are not read as conflicts or rule-outs.</summary>
        public bool InterferenceSetAsideHtla { get; set; } = true;
        /// <summary>Rouleaux: cells reacting only at IS/37 °C (AHG nonreactive, autocontrol reactive) are not read for rule-outs or scores.</summary>
        public bool InterferenceSetAsideRouleaux { get; set; } = true;
        /// <summary>Anti-CD38: an untreated run panreactive at IAT whose DTT-treated run is not is left out of rule-outs and scores; the DTT run is scored.</summary>
        public bool InterferenceDttScoring { get; set; } = true;
        /// <summary>
        /// Anti-CD38 with therapy recorded and no DTT run that resolves it: the baseline IAT reactions (within one grade
        /// of the modal grade) are not read as conflicts, so a subset reacting more strongly (a possible alloantibody,
        /// anti-K) is scored on its own cells. Applied only when such a stronger subset is present.
        /// </summary>
        public bool InterferenceSetAsideAntiCd38Baseline { get; set; } = true;

        // ── Combinations and masked antibodies (round 3 #10-#13) ─────────────

        /// <summary>
        /// The multiple-antibody solver may use a probably-excluded antibody (heterozygous or weak rule-out
        /// cells only) at a cost penalty (#13). A firmly excluded antibody never takes part, and a ruled-out
        /// member of the best set is only reported, never added to the suspected list.
        /// </summary>
        public bool SolverConsidersRuledOut { get; set; } = true;
        /// <summary>
        /// Strength-based unmasking (#10): an antibody whose antigen is found only on cells another antibody
        /// explains is listed as possibly masked when those cells react more strongly than the other antibody alone.
        /// </summary>
        public bool SolverStrengthUnmasking { get; set; } = true;
        /// <summary>
        /// Additive strength model (#11): how many grades stronger (0–2) a cell carrying the antigens of two
        /// antibodies may react than the stronger antibody alone, without counting against the pair. The
        /// default 0 reads a cell as reacting with its strongest antibody: tuned on the study, where 1 hid
        /// anti-E beside anti-c + anti-Jka (the extra grade was put down to the pair). A lab whose technique
        /// shows mixtures adding up can set 1.
        /// </summary>
        public int SolverCombinationBoostGrades { get; set; } = 0;

        // ── Clinical workflow (round 2 #11-20) ─────────────────────────────────

        /// <summary>
        /// When true, a second technologist (a different login from whoever entered the grades)
        /// must verify the reaction grid before an identification can be confirmed (#16).
        /// </summary>
        public bool RequireGridReview { get; set; }
        /// <summary>
        /// Validity of a specimen from a patient with no transfusion or pregnancy in the dating
        /// look-back, in days after collection (#18). 0 = no limit (the lab's policy decides).
        /// </summary>
        public int UntransfusedSpecimenValidityDays { get; set; }
        /// <summary>
        /// The Worklist lists identifications confirmed within this many days whose new clinically
        /// significant antibodies have no critical-result call recorded (#19). 0 turns the list off.
        /// </summary>
        public int CriticalCallLookbackDays { get; set; } = 30;
        /// <summary>Antibodies highlighted as evanescent on the antibody history card (#15), by antigen.</summary>
        public string EvanescentAntibodies { get; set; } = DefaultEvanescentAntibodies;
        public const string DefaultEvanescentAntibodies = "Jka, Jkb, Fya, Fyb, E";
        public const int MaxSpecimenValidityDays = 90;
        public const int MaxCriticalCallLookbackDays = 365;

        /// <summary>The evanescent antigens as a set (exact case).</summary>
        public System.Collections.Generic.IReadOnlyList<string> EvanescentAntigenList()
        {
            return (EvanescentAntibodies ?? string.Empty)
                .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(a => a.Trim())
                .Select(a => a.StartsWith("anti-", StringComparison.OrdinalIgnoreCase) ? a[5..] : a)
                .Where(AntigenConstants.IsKnown)
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>Unknown antigen names in an evanescent list, or null when every name is known.</summary>
        public static string? EvanescentProblem(string? text)
        {
            var unknown = (text ?? string.Empty)
                .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(a => a.Trim())
                .Select(a => a.StartsWith("anti-", StringComparison.OrdinalIgnoreCase) ? a[5..] : a)
                .Where(a => !AntigenConstants.IsKnown(a))
                .ToList();
            return unknown.Count == 0 ? null : "not a known antigen (exact case): " + string.Join(", ", unknown);
        }

        /// <summary>Normalizes the evanescent list: known antigens only, exact case, in entry order.</summary>
        public static string NormalizeEvanescent(string? text) =>
            string.Join(", ", new LabSettings { EvanescentAntibodies = text ?? string.Empty }.EvanescentAntigenList());

        public string IdentificationRuleLabel =>
            $"{IdentificationCellCount} + {IdentificationCellCount}";

        public static LabSettings CreateDefault() => new();

        /// <summary>
        /// An independent copy of these settings. Every property is a string or a value type, so a
        /// member-wise copy is a deep copy (LabSettingsSnapshotTests checks this stays true). A long
        /// operation (an analysis run, a report, the Worklist, the study) takes one copy at its start
        /// and reads only that, so a Preferences save part-way through cannot give it a mix of old and
        /// new values.
        /// </summary>
        public LabSettings Clone() => (LabSettings)MemberwiseClone();

        public void Clamp()
        {
            if (ProbabilityThreshold < 0.3) ProbabilityThreshold = 0.3;
            if (ProbabilityThreshold > 0.95) ProbabilityThreshold = 0.95;
            if (IdentificationCellCount < 1 || IdentificationCellCount > 3)
                IdentificationCellCount = 3;
            if (AcsRuleoutCount < 1 || AcsRuleoutCount > 5)
                AcsRuleoutCount = 3;
            if (SeparationCellCount < 0 || SeparationCellCount > 5)
                SeparationCellCount = 1;
            if (DefaultMinRuleoutCount < 1 || DefaultMinRuleoutCount > 5)
                DefaultMinRuleoutCount = 1;
            if (ExpirationWarningDays < 1) ExpirationWarningDays = 1;
            if (ExpirationWarningDays > 90) ExpirationWarningDays = 90;
            if (DefaultSpecimenDatingDays < 0) DefaultSpecimenDatingDays = 0;
            if (DefaultSpecimenDatingDays > 14) DefaultSpecimenDatingDays = 14;
            if (RhigPassiveWindowDays < 1) RhigPassiveWindowDays = 1;
            if (RhigPassiveWindowDays > 365) RhigPassiveWindowDays = 365;
            if (DatingTransfusionLookbackDays < 1) DatingTransfusionLookbackDays = 1;
            if (DatingTransfusionLookbackDays > 365) DatingTransfusionLookbackDays = 365;
            if (TurnaroundThresholdDays < 1) TurnaroundThresholdDays = 1;
            if (TurnaroundThresholdDays > 60) TurnaroundThresholdDays = 60;
            if (RecentTransfusionWindowDays < 1) RecentTransfusionWindowDays = 1;
            if (RecentTransfusionWindowDays > 365) RecentTransfusionWindowDays = 365;
            if (SessionLockMinutes < 0) SessionLockMinutes = 0;
            LiveRefreshSeconds = Services.LiveRefresh.ClampSeconds(LiveRefreshSeconds);
            if (SessionLockMinutes > Services.InactivityLock.MaxMinutes) SessionLockMinutes = Services.InactivityLock.MaxMinutes;
            if (MaxDatabaseSizeMb < 50) MaxDatabaseSizeMb = 50;
            LikelihoodFalsePositivePercent = Math.Clamp(LikelihoodFalsePositivePercent, 1, 20);
            LikelihoodFalseNegativePercent = Math.Clamp(LikelihoodFalseNegativePercent, 1, 30);
            LikelihoodHeterozygousFalseNegativePercent = Math.Clamp(LikelihoodHeterozygousFalseNegativePercent, 1, 50);
            if (Array.IndexOf(IdentificationRuleModes, IdentificationRuleMode) < 0)
                IdentificationRuleMode = DefaultIdentificationRuleMode;
            RuleoutExcludedCellCount = Math.Clamp(RuleoutExcludedCellCount, 1, 5);
            if (Array.IndexOf(WeakBatchModes, WeakBatchMode) < 0) WeakBatchMode = "Auto";
            WeakBatchHeterozygousFalseNegativePercent = Math.Clamp(WeakBatchHeterozygousFalseNegativePercent, 1, 80);
            ReconsiderationLikelihoodRatio = ReconsiderationLikelihoodRatio <= 0 ? 0
                : Math.Clamp(ReconsiderationLikelihoodRatio, 2, MaxReconsiderationLikelihoodRatio);
            ReconsiderationSingleCellLikelihoodRatio = ReconsiderationSingleCellLikelihoodRatio <= 0 ? 0
                : Math.Clamp(ReconsiderationSingleCellLikelihoodRatio, 2, MaxReconsiderationLikelihoodRatio);
            SolverCombinationBoostGrades = Math.Clamp(SolverCombinationBoostGrades, 0, 2);
            AntibodyPriorOverrides = (AntibodyPriorOverrides ?? "").Length > MaxAntibodyPriorOverridesLength
                ? "" : Services.Analysis.AntibodyPrevalenceModel.Normalize(AntibodyPriorOverrides);
            if (MaxDatabaseSizeMb > 10240) MaxDatabaseSizeMb = 10240;
            if (BackupIntervalHours < 0) BackupIntervalHours = 0;
            if (BackupIntervalHours > MaxBackupIntervalHours) BackupIntervalHours = MaxBackupIntervalHours;
            if (BackupKeepCount < 1) BackupKeepCount = 1;
            if (BackupKeepCount > MaxBackupKeepCount) BackupKeepCount = MaxBackupKeepCount;
            BackupFolder = (BackupFolder ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(LabName))
                LabName = "Immunohematology Laboratory";
            if (string.IsNullOrWhiteSpace(DefaultSpecimenType) ||
                Array.IndexOf(new[] { "serum", "plasma", "eluate" }, DefaultSpecimenType) < 0)
                DefaultSpecimenType = "serum";
            DefaultIdentifiedBy = NormalizeInitials(DefaultIdentifiedBy);
            ExtraPhases = ExtraPhaseParser.NormalizeList(ExtraPhases);
            ReactionGradeScale = (ReactionGradeScale ?? "").Trim();
            ReactionGradeSynonyms = (ReactionGradeSynonyms ?? "").Trim();
            MethodNames = (MethodNames ?? "").Trim();
            AntigramWindowBounds = (AntigramWindowBounds ?? "").Trim();
            Theme = Themes.ThemeManager.Normalize(Theme);
            UiLanguage = Localization.UiLanguages.Normalize(UiLanguage);
            LogLevel = Services.Logging.LogLevelSwitch.Normalize(LogLevel);
            // Keep the known antigens and drop unknown names from a hand-edited settings file.
            _ = AntigenConstants.TryParseAcsAdditions(AcsAdditionalAntigens, out var acsAdditions, out _);
            AcsAdditionalAntigens = acsAdditions;
            ReportTemplate.Clamp(this);
            LisOutboundFolder = (LisOutboundFolder ?? "").Trim();
            LisSendingApplication = Services.Lis.Hl7Settings.CleanName(LisSendingApplication, "HemoIQ");
            LisSendingFacility = Services.Lis.Hl7Settings.CleanName(LisSendingFacility, "");
            LisReceivingApplication = Services.Lis.Hl7Settings.CleanName(LisReceivingApplication, "");
            LisReceivingFacility = Services.Lis.Hl7Settings.CleanName(LisReceivingFacility, "");
            if (LisProcessingId is not ("P" or "T")) LisProcessingId = "P";
            if (LisEncoding is not ("UTF-8" or "ASCII")) LisEncoding = "UTF-8";
            LisInboundFolder = (LisInboundFolder ?? "").Trim();
            NightlyExportFolder = (NightlyExportFolder ?? "").Trim();
            NightlyExportHour = Math.Clamp(NightlyExportHour, 0, 23);
            DeidAllowList = (DeidAllowList ?? "").Trim();
            if (DeidAllowList.Length > MaxDeidAllowListLength) DeidAllowList = DeidAllowList[..MaxDeidAllowListLength];
            if (!Services.Updates.UpdateCheckService.IsAcceptableManifestUrl(UpdateManifestUrl))
                UpdateManifestUrl = Services.Updates.UpdateCheckService.DefaultManifestUrl;
            CriticalTiters = Services.CriticalTiterTable.TryParse(CriticalTiters, out var critical, out _)
                ? critical.Format() : Services.CriticalTiterTable.Default;
            PrenatalFollowUpBelowCritical = ClampNote(PrenatalFollowUpBelowCritical, DefaultPrenatalFollowUpBelowCritical);
            PrenatalFollowUpAtCritical = ClampNote(PrenatalFollowUpAtCritical, DefaultPrenatalFollowUpAtCritical);
            UntransfusedSpecimenValidityDays = Math.Clamp(UntransfusedSpecimenValidityDays, 0, MaxSpecimenValidityDays);
            CriticalCallLookbackDays = Math.Clamp(CriticalCallLookbackDays, 0, MaxCriticalCallLookbackDays);
            EvanescentAntibodies = EvanescentAntibodies == null ? DefaultEvanescentAntibodies : NormalizeEvanescent(EvanescentAntibodies);
        }

        private static string ClampNote(string? note, string fallback)
        {
            if (note == null) return fallback;
            var t = note.Trim();
            return t.Length <= MaxFollowUpLength ? t : t[..MaxFollowUpLength];
        }

        /// <summary>
        /// Reads a decimal typed with either a decimal point or, as on comma-decimal regional
        /// settings, a single decimal comma ("0.70" or "0,70"). Thousands separators are refused.
        /// </summary>
        public static bool TryParseDecimal(string? text, out double value)
        {
            value = 0;
            var t = (text ?? string.Empty).Trim();
            if (t.Length == 0) return false;
            if (t.Contains(',') && !t.Contains('.') && t.Count(ch => ch == ',') == 1) t = t.Replace(',', '.');
            if (t.Contains(',')) return false;
            return double.TryParse(t, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture, out value);
        }

        public static string NormalizeInitials(string? initials)
        {
            var t = (initials ?? string.Empty).Trim();
            return t.Length <= 12 ? t : t[..12];
        }

        public static DateTime? DefaultExpirationDate(DateTime today, int datingDays)
        {
            if (datingDays <= 0) return null;
            return today.Date.AddDays(datingDays);
        }

        /// <summary>The Worklist count cards, in display order.</summary>
        public static readonly string[] WorklistCategories = { "Incomplete", "Stale", "Expiring", "Expired", "Review", "Titer" };

        /// <summary>The count card a Worklist kind belongs to. Every kind belongs to exactly one.</summary>
        public static string WorklistCategory(WorklistKind kind) => kind switch
        {
            WorklistKind.IncompleteReactions => "Incomplete",
            WorklistKind.StaleAnalysis => "Stale",
            WorklistKind.ExpiringSpecimen or WorklistKind.ExpiringPanel => "Expiring",
            WorklistKind.ExpiredSpecimen or WorklistKind.ExpiredPanel => "Expired",
            WorklistKind.CriticalTiter => "Titer",
            _ => "Review"
        };

        public bool ShowsWorklistCategory(string category) => category switch
        {
            "Incomplete" => WorklistShowIncomplete,
            "Stale" => WorklistShowStale,
            "Expiring" => WorklistShowExpiring,
            "Expired" => WorklistShowExpired,
            "Review" => WorklistShowReview,
            "Titer" => WorklistShowTiter,
            _ => true
        };

        public void SetWorklistCategory(string category, bool show)
        {
            switch (category)
            {
                case "Incomplete": WorklistShowIncomplete = show; break;
                case "Stale": WorklistShowStale = show; break;
                case "Expiring": WorklistShowExpiring = show; break;
                case "Expired": WorklistShowExpired = show; break;
                case "Review": WorklistShowReview = show; break;
                case "Titer": WorklistShowTiter = show; break;
            }
        }

        public bool ShowsWorklistKind(WorklistKind kind) => ShowsWorklistCategory(WorklistCategory(kind));

        /// <summary>True when this category is the only one shown.</summary>
        public bool IsWorklistCategoryIsolated(string category) =>
            ShowsWorklistCategory(category) &&
            System.Linq.Enumerable.All(WorklistCategories, c => c == category || !ShowsWorklistCategory(c));

        public bool ShowsAllWorklistCategories => System.Linq.Enumerable.All(WorklistCategories, ShowsWorklistCategory);

        /// <summary>Shows only <paramref name="category"/>, or every category when it was already the only one.</summary>
        public void IsolateOrRestoreWorklistCategory(string category)
        {
            if (System.Array.IndexOf(WorklistCategories, category) < 0) return;
            var restore = IsWorklistCategoryIsolated(category);
            foreach (var c in WorklistCategories) SetWorklistCategory(c, restore || c == category);
        }

        public string ClinicalSettingsJson()
        {
            var json = JsonSerializer.Serialize(ClinicalSnapshot());
            // Round 3 settings that change verdicts or the evidence: added only when they differ from the
            // behaviour before round 3, so an analysis saved before round 3 is stale exactly when it may differ.
            var extras = new System.Collections.Generic.List<string>();
            // Compared with the pre-round-3 method, so analyses saved before the default changed are stale.
            if (IdentificationRuleMode != LegacyIdentificationRuleMode)
                extras.Add($"\"IdentificationRuleMode\":{JsonSerializer.Serialize(IdentificationRuleMode)}");
            if (RuleoutExcludedCellCount != 2)
                extras.Add($"\"RuleoutExcludedCellCount\":{RuleoutExcludedCellCount}");
            if (WeakBatchMode != "Auto")
                extras.Add($"\"WeakBatchMode\":{JsonSerializer.Serialize(WeakBatchMode)}");
            if (WeakBatchHeterozygousFalseNegativePercent != 50)
                extras.Add($"\"WeakBatchHeterozygousFalseNegativePercent\":{WeakBatchHeterozygousFalseNegativePercent}");
            if (!string.IsNullOrEmpty(AntibodyPriorOverrides))
                extras.Add($"\"AntibodyPriorOverrides\":{JsonSerializer.Serialize(AntibodyPriorOverrides)}");
            if (ReconsiderationLikelihoodRatio != DefaultReconsiderationLikelihoodRatio)
                extras.Add($"\"ReconsiderationLikelihoodRatio\":{ReconsiderationLikelihoodRatio}");
            if (ReconsiderationSingleCellLikelihoodRatio != DefaultReconsiderationSingleCellLikelihoodRatio)
                extras.Add($"\"ReconsiderationSingleCellLikelihoodRatio\":{ReconsiderationSingleCellLikelihoodRatio}");
            if (!SolverConsidersRuledOut)
                extras.Add("\"SolverConsidersRuledOut\":false");
            if (!SolverStrengthUnmasking)
                extras.Add("\"SolverStrengthUnmasking\":false");
            if (SolverCombinationBoostGrades != 0)
                extras.Add($"\"SolverCombinationBoostGrades\":{SolverCombinationBoostGrades}");
            return extras.Count == 0 ? json : json[..^1] + "," + string.Join(",", extras) + "}";
        }

        /// <summary>
        /// True when a saved analysis used a different score threshold, ID cell
        /// rule, ACS count, default rule-out count, or extra-phase list.
        /// Lab name and other display settings are ignored. A blank snapshot
        /// is not treated as a change.
        /// </summary>
        public static bool ClinicalSettingsDiffer(string? savedJson, string currentJson) =>
            !string.IsNullOrWhiteSpace(savedJson) &&
            !string.Equals(savedJson.Trim(), currentJson, StringComparison.Ordinal);

        public object ClinicalSnapshot() => new
        {
            ProbabilityThreshold,
            IdentificationCellCount,
            AcsRuleoutCount,
            AcsAdditionalAntigens,
            DefaultMinRuleoutCount,
            SeparationCellCount,
            ExtraPhases,
            RecentTransfusionWindowDays
        };

        public string IsolatedWorklistLabel =>
            IsWorklistCategoryIsolated("Incomplete") ? "Showing only incomplete work." :
            IsWorklistCategoryIsolated("Stale") ? "Showing only stale analyses." :
            IsWorklistCategoryIsolated("Expiring") ? "Showing only items nearing expiration." :
            IsWorklistCategoryIsolated("Expired") ? "Showing only expired specimens and panels." :
            IsWorklistCategoryIsolated("Review") ? "Showing only items to review." :
            IsWorklistCategoryIsolated("Titer") ? "Showing only critical titers." :
            "";
    }
}

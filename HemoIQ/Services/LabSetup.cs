using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>
    /// What the first-run setup wizard (round 2 #38) collected. A null field means its step was skipped
    /// and that setting is left as it is.
    /// </summary>
    public sealed class LabSetupChoices
    {
        public string? LabName { get; set; }
        public string? Department { get; set; }
        public string? ReportAddress { get; set; }
        public string? ReportPhone { get; set; }
        public string? ReportAccreditation { get; set; }
        public string? AcsAdditionalAntigens { get; set; }
        public string? BackupFolder { get; set; }
        public int? BackupIntervalHours { get; set; }
        public int? BackupKeepCount { get; set; }
        public string? Theme { get; set; }
    }

    /// <summary>
    /// The first-run lab setup (round 2 #38): when it is offered, and applying the wizard's choices to the
    /// settings with one audit event. The wizard itself (Views/Dialogs/LabSetupWizard) only collects.
    /// </summary>
    public static class LabSetup
    {
        /// <summary>Audit action of every completed or skipped setup; its presence means "do not offer again at start-up".</summary>
        public const string AuditAction = "lab_setup";
        public const string Completed = "completed";
        public const string Skipped = "skipped";

        /// <summary>True when the settings still carry no lab profile: the default lab name and no report header.</summary>
        public static bool HasNoLabProfile(LabSettings s)
        {
            var defaults = LabSettings.CreateDefault();
            return string.Equals((s.LabName ?? "").Trim(), defaults.LabName, StringComparison.Ordinal) &&
                   string.IsNullOrWhiteSpace(s.Department) && string.IsNullOrWhiteSpace(s.ReportAddress) &&
                   string.IsNullOrWhiteSpace(s.ReportPhone) && string.IsNullOrWhiteSpace(s.ReportAccreditation);
        }

        /// <summary>True when this database has no setup on record and the settings have no lab profile.</summary>
        public static bool IsNeeded(DatabaseService db, LabSettings s) =>
            HasNoLabProfile(s) && db.GetAuditEventsByAction(AuditAction).Count == 0;

        /// <summary>
        /// Whether to open the wizard at start-up: only in the real application (never in a test host, which
        /// sets <see cref="AppDataPaths.RootOverride"/> and has no <c>App</c>), outside training, when needed.
        /// </summary>
        public static bool ShouldOfferAtStartup(bool isRealApplication, bool isTraining, DatabaseService db, LabSettings s) =>
            isRealApplication && AppDataPaths.RootOverride == null && !isTraining && IsNeeded(db, s);

        /// <summary>Checks the choices; the problems, empty when they can be applied.</summary>
        public static List<string> Validate(LabSetupChoices c)
        {
            var problems = new List<string>();
            if (c.LabName != null && c.LabName.Trim().Length == 0)
                problems.Add("Enter the laboratory name, or skip the step.");
            if (c.AcsAdditionalAntigens != null &&
                !AntigenConstants.TryParseAcsAdditions(c.AcsAdditionalAntigens, out _, out var acsProblem))
                problems.Add(acsProblem ?? "The additional ACS antigens are not valid.");
            if (c.BackupIntervalHours is int hours && (hours < 0 || hours > LabSettings.MaxBackupIntervalHours))
                problems.Add($"Back up every 0 (off) to {LabSettings.MaxBackupIntervalHours} hours.");
            if (c.BackupKeepCount is int keep && (keep < 1 || keep > LabSettings.MaxBackupKeepCount))
                problems.Add($"Keep 1 to {LabSettings.MaxBackupKeepCount} backups.");
            if (c.Theme != null && !string.Equals(Themes.ThemeManager.Normalize(c.Theme), c.Theme, StringComparison.Ordinal))
                problems.Add($"Unknown theme '{c.Theme}'.");
            return problems;
        }

        private static object Snapshot(LabSettings s) => new
        {
            s.LabName, s.Department, s.ReportAddress, s.ReportPhone, s.ReportAccreditation,
            s.AcsAdditionalAntigens, s.BackupFolder, s.BackupIntervalHours, s.BackupKeepCount, s.Theme,
        };

        /// <summary>
        /// Applies the choices (skipped steps leave their settings alone), saves the settings and records
        /// one <see cref="AuditAction"/> event with the before and after values and the outcome
        /// (<see cref="Completed"/> or <see cref="Skipped"/>). Requires Configure preferences.
        /// Returns the names of the settings that changed.
        /// </summary>
        public static List<string> Apply(DatabaseService db, ISettingsProvider settings, LabSetupChoices c, string outcome)
        {
            AccessControl.Demand(db, Permission.ConfigurePreferences);
            var problems = Validate(c);
            if (problems.Count > 0) throw new ArgumentException(string.Join(" ", problems));

            var s = settings.Current;
            var before = JsonSerializer.Serialize(Snapshot(s));
            var beforeValues = JsonSerializer.SerializeToElement(Snapshot(s));
            if (c.LabName != null) s.LabName = c.LabName.Trim();
            if (c.Department != null) s.Department = c.Department.Trim();
            if (c.ReportAddress != null) s.ReportAddress = c.ReportAddress.Trim();
            if (c.ReportPhone != null) s.ReportPhone = c.ReportPhone.Trim();
            if (c.ReportAccreditation != null) s.ReportAccreditation = c.ReportAccreditation.Trim();
            if (c.AcsAdditionalAntigens != null && AntigenConstants.TryParseAcsAdditions(c.AcsAdditionalAntigens, out var acs, out _))
                s.AcsAdditionalAntigens = acs;
            if (c.BackupFolder != null) s.BackupFolder = c.BackupFolder.Trim();
            if (c.BackupIntervalHours is int hours) s.BackupIntervalHours = hours;
            if (c.BackupKeepCount is int keep) s.BackupKeepCount = keep;
            if (c.Theme != null) s.Theme = Themes.ThemeManager.Normalize(c.Theme);
            settings.Save();

            var afterValues = JsonSerializer.SerializeToElement(Snapshot(settings.Current));
            var changed = afterValues.EnumerateObject()
                .Where(p => p.Value.GetRawText() != beforeValues.GetProperty(p.Name).GetRawText())
                .Select(p => p.Name).ToList();
            db.AppendAudit(AuditAction, "settings", "lab", outcome, before, afterValues.GetRawText());
            return changed;
        }

        /// <summary>"Skip setup": records that setup was declined so it is not offered again at start-up (Tools still opens it).</summary>
        public static void RecordSkipped(DatabaseService db, ISettingsProvider settings) =>
            Apply(db, settings, new LabSetupChoices(), Skipped);
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using HemoIQ.Data.Providers;
using HemoIQ.Data.Repositories;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>
    /// The per-analysis identification rule override of a specimen (round 3 #31), in
    /// <c>identification_rule_overrides</c> (migration 18), one row per specimen. Setting and clearing are
    /// audited with the reason; both are refused on a confirmed or cancelled investigation, which must first
    /// be reopened (Clear confirmation with a reason). The lab-wide rule in Preferences is never changed.
    /// </summary>
    public partial class DatabaseService : IIdentificationRuleOverrideRepository
    {
        internal const string RuleOverrideMigrationDescription =
            "Per-analysis identification rule override (identification_rule_overrides)";

        /// <summary>Migration 18 (SQLite): the identification_rule_overrides table.</summary>
        private void MigrateIdentificationRuleOverrides()
        {
            ExecNonQuery($@"
                CREATE TABLE IF NOT EXISTS identification_rule_overrides (
                    specimen_id TEXT PRIMARY KEY,
                    cell_count INTEGER CHECK (cell_count IS NULL OR cell_count BETWEEN 1 AND 3),
                    rule_mode TEXT CHECK (rule_mode IS NULL OR rule_mode IN ('3+3', 'Fisher', 'Either')),
                    reason TEXT NOT NULL CHECK (length(reason) BETWEEN 1 AND {IdentificationRuleOverrides.MaxReasonLength}),
                    set_by TEXT NOT NULL,
                    set_at TEXT NOT NULL,
                    CHECK (cell_count IS NOT NULL OR rule_mode IS NOT NULL),
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");
        }

        /// <summary>Migration 18 (SQL Server): the same table and checks as <see cref="MigrateIdentificationRuleOverrides"/>.</summary>
        private void SqlServerIdentificationRuleOverrides()
        {
            ExecNonQuery($@"
                CREATE TABLE identification_rule_overrides (
                    specimen_id {KeyText} NOT NULL PRIMARY KEY,
                    cell_count INT NULL CHECK (cell_count IS NULL OR cell_count BETWEEN 1 AND 3),
                    rule_mode {T(16)} NULL CHECK (rule_mode IS NULL OR rule_mode IN ('3+3', 'Fisher', 'Either')),
                    reason {TMax} NOT NULL CHECK (LEN(reason) BETWEEN 1 AND {IdentificationRuleOverrides.MaxReasonLength}),
                    set_by {TMax} NOT NULL,
                    set_at {TMax} NOT NULL,
                    CHECK (cell_count IS NOT NULL OR rule_mode IS NOT NULL),
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");
        }

        /// <summary>The specimen's per-analysis identification rule override, or null when it uses the lab default.</summary>
        public IdentificationRuleOverride? GetIdentificationRuleOverride(string specimenId)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT specimen_id, cell_count, rule_mode, reason, set_by, set_at
                FROM identification_rule_overrides WHERE specimen_id = $sid";
            cmd.Parameters.AddWithValue("$sid", specimenId);
            using var r = cmd.ExecuteReader();
            return r.Read() ? ReadRuleOverride(r) : null;
        }

        /// <summary>Every specimen's override, keyed by accession number (one read for the Worklist).</summary>
        public Dictionary<string, IdentificationRuleOverride> GetAllIdentificationRuleOverrides()
        {
            var map = new Dictionary<string, IdentificationRuleOverride>(StringComparer.Ordinal);
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT specimen_id, cell_count, rule_mode, reason, set_by, set_at
                FROM identification_rule_overrides";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var o = ReadRuleOverride(r);
                map[o.SpecimenId] = o;
            }
            return map;
        }

        private static IdentificationRuleOverride ReadRuleOverride(System.Data.Common.DbDataReader r) => new()
        {
            SpecimenId = r.GetString(0),
            CellCount = r.IsDBNull(1) ? null : Convert.ToInt32(r.GetValue(1), CultureInfo.InvariantCulture),
            RuleMode = r.IsDBNull(2) ? null : r.GetString(2),
            Reason = r.GetString(3),
            SetBy = r.GetString(4),
            SetAt = r.GetString(5),
        };

        /// <summary>
        /// Sets or changes the identification rule for this specimen's analysis only: N (1 to 3), the method,
        /// or both (null keeps the lab's value), with a required reason. Validated by
        /// <see cref="IdentificationRuleOverrides.Validate"/>. Needs permission to record results; refused on a
        /// confirmed or cancelled investigation (<see cref="RecordLockedException"/>). Audited
        /// (<c>set_identification_rule_override</c>) with the values before and after; a save that changes
        /// nothing writes nothing. The analysis becomes out of date until it is run again.
        /// </summary>
        public void SetIdentificationRuleOverride(string specimenId, int? cellCount, string? ruleMode, string reason)
        {
            EnsureCanRecord();
            var specimen = GetSpecimen(specimenId) ?? throw new ArgumentException($"Specimen {specimenId} not found.");
            EnsureSpecimenUnlocked(specimen.AccessionNumber);
            var (n, mode, why) = IdentificationRuleOverrides.Validate(cellCount, ruleMode, reason);
            var before = GetIdentificationRuleOverride(specimen.AccessionNumber);
            if (before != null && before.CellCount == n && before.RuleMode == mode && before.Reason == why) return;
            var by = Session.CurrentLogin;
            var at = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            RunInTransaction(() =>
            {
                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = "DELETE FROM identification_rule_overrides WHERE specimen_id = $sid";
                    cmd.Parameters.AddWithValue("$sid", specimen.AccessionNumber);
                    cmd.ExecuteNonQuery();
                    cmd.CommandText = @"
                        INSERT INTO identification_rule_overrides (specimen_id, cell_count, rule_mode, reason, set_by, set_at)
                        VALUES ($sid, $n, $mode, $why, $by, $at)";
                    cmd.Parameters.AddWithValue("$n", (object?)n ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$mode", (object?)mode ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$why", why);
                    cmd.Parameters.AddWithValue("$by", by);
                    cmd.Parameters.AddWithValue("$at", at);
                    cmd.ExecuteNonQuery();
                }
                AppendAudit(IdentificationRuleOverrides.SetAction, "specimen", specimen.AccessionNumber, why,
                    RuleOverrideAuditJson(before), JsonSerializer.Serialize(new { cellCount = n, ruleMode = mode }));
            });
        }

        /// <summary>
        /// Removes the specimen's override, so its analysis uses the lab-wide rule again. Needs a reason and
        /// permission to record results; refused on a confirmed or cancelled investigation. Audited
        /// (<c>clear_identification_rule_override</c>); nothing is written when there is no override.
        /// </summary>
        public void ClearIdentificationRuleOverride(string specimenId, string reason)
        {
            EnsureCanRecord();
            var specimen = GetSpecimen(specimenId) ?? throw new ArgumentException($"Specimen {specimenId} not found.");
            EnsureSpecimenUnlocked(specimen.AccessionNumber);
            var why = reason?.Trim() ?? string.Empty;
            if (why.Length == 0)
                throw new ReasonRequiredException("A reason is required to return this analysis to the lab's identification rule.",
                    new[] { "identification rule for this analysis" });
            var before = GetIdentificationRuleOverride(specimen.AccessionNumber);
            if (before == null) return;
            RunInTransaction(() =>
            {
                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = "DELETE FROM identification_rule_overrides WHERE specimen_id = $sid";
                    cmd.Parameters.AddWithValue("$sid", specimen.AccessionNumber);
                    cmd.ExecuteNonQuery();
                }
                AppendAudit(IdentificationRuleOverrides.ClearAction, "specimen", specimen.AccessionNumber, why,
                    RuleOverrideAuditJson(before), null);
            });
        }

        /// <summary>
        /// When the specimen's override was last set or cleared, local "yyyy-MM-ddTHH:mm:ss" (from the audit
        /// log, so a clear counts too); null when it never changed.
        /// </summary>
        public string? IdentificationRuleOverrideChangedAt(string specimenId)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = $@"
                SELECT MAX(occurred_at_utc) FROM audit_events
                WHERE action IN ('{IdentificationRuleOverrides.SetAction}', '{IdentificationRuleOverrides.ClearAction}')
                  AND entity_type = 'specimen' AND entity_id = $sid";
            cmd.Parameters.AddWithValue("$sid", specimenId);
            return ToLocalStamp(cmd.ExecuteScalar() as string);
        }

        /// <summary>
        /// <see cref="IdentificationRuleOverrideChangedAt"/> for every specimen whose override ever changed,
        /// keyed by accession number (one read for the Worklist).
        /// </summary>
        public Dictionary<string, string> GetIdentificationRuleOverrideChangeTimes()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            using var cmd = CreateCommand();
            cmd.CommandText = $@"
                SELECT entity_id, MAX(occurred_at_utc) FROM audit_events
                WHERE action IN ('{IdentificationRuleOverrides.SetAction}', '{IdentificationRuleOverrides.ClearAction}')
                  AND entity_type = 'specimen' AND entity_id IS NOT NULL
                GROUP BY entity_id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r.IsDBNull(0) || r.IsDBNull(1)) continue;
                if (ToLocalStamp(r.GetString(1)) is string local)
                    map[r.GetString(0)] = local;
            }
            return map;
        }

        /// <summary>
        /// The settings the specimen's analysis runs with: a copy of <paramref name="settings"/> with the
        /// specimen's override applied (<see cref="IdentificationRuleOverrides.Apply"/>).
        /// </summary>
        public LabSettings EffectiveAnalysisSettings(string specimenId, LabSettings settings) =>
            IdentificationRuleOverrides.Apply(settings, GetIdentificationRuleOverride(specimenId));

        private static string? RuleOverrideAuditJson(IdentificationRuleOverride? o) =>
            o == null ? null : JsonSerializer.Serialize(new { cellCount = o.CellCount, ruleMode = o.RuleMode, reason = o.Reason, setBy = o.SetBy, setAt = o.SetAt });

        private static string? ToLocalStamp(string? utcText)
        {
            if (string.IsNullOrEmpty(utcText) ||
                !DateTime.TryParse(utcText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var utc))
                return null;
            return utc.ToLocalTime().ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        }
    }
}

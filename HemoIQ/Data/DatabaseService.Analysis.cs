using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using HemoIQ.Data.Providers;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>Derived analysis output: suspected antibodies, rule-outs, snapshots, and analysis currency.</summary>
    public partial class DatabaseService
    {
        public void SetSpecimenLastAnalyzed(string specimenId)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                UPDATE specimens SET last_analyzed_at = $now WHERE accession_number = $id";
            cmd.Parameters.AddWithValue("$now", DateTime.Now.ToString("o")[..19]);
            cmd.Parameters.AddWithValue("$id", specimenId);
            cmd.ExecuteNonQuery();
        }

        /// <summary>
        /// Why the specimen's last analysis is out of date, or null. See <see cref="Services.AnalysisCurrency"/>:
        /// grades saved after it, rules or Preferences changed after it (audit log), or this workstation's
        /// clinical Preferences differing from those saved with the analysis.
        /// </summary>
        public string? AnalysisStaleText(string specimenId) =>
            GetSpecimen(specimenId) is Specimen s
                ? Services.AnalysisCurrency.StaleReason(s, LastAnalysisConfigurationChange(), SettingsDrifted(s),
                    IdentificationRuleOverrideChangedAt(s.AccessionNumber))
                : null;

        /// <summary>
        /// True when an unconfirmed analysis was saved with clinical Preferences that differ from this
        /// workstation's current ones (for example another workstation's settings, or an unaudited change).
        /// </summary>
        public bool SettingsDrifted(Specimen s) => SettingsDrifted(s, Settings.Current);

        /// <summary>
        /// <see cref="SettingsDrifted(Specimen)"/> against the given settings, for an operation that
        /// took its own copy (the Worklist) so every specimen is compared with the same values.
        /// The specimen's per-analysis identification rule override (round 3 #31) is applied first, so an
        /// analysis run with its override is current, and setting or clearing the override makes it stale.
        /// </summary>
        public bool SettingsDrifted(Specimen s, LabSettings settings) =>
            !s.HasFinalCall && s.LastAnalyzedAt != null &&
            LabSettings.ClinicalSettingsDiffer(GetLatestAnalysisSnapshot(s.AccessionNumber)?.SettingsJson,
                EffectiveAnalysisSettings(s.AccessionNumber, settings).ClinicalSettingsJson());

        public bool IsSpecimenAnalysisStale(string specimenId) =>
            GetAnalysisStaleReason(specimenId) != AnalysisStaleReason.None;

        public AnalysisStaleReason GetAnalysisStaleReason(string specimenId)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT reactions_updated_at, last_analyzed_at, final_antibodies FROM specimens
                WHERE accession_number = $id";
            cmd.Parameters.AddWithValue("$id", specimenId);
            string? ru;
            string? la;
            string? finalId;
            using (var r = cmd.ExecuteReader())
            {
                if (!r.Read()) return AnalysisStaleReason.None;
                ru = r.IsDBNull(0) ? null : r.GetString(0);
                la = r.IsDBNull(1) ? null : r.GetString(1);
                finalId = r.IsDBNull(2) ? null : r.GetString(2);
            }
            var reactionsChanged = ReactionsChangedSinceAnalysis(ru, la);
            var preferencesChanged = false;
            if (string.IsNullOrWhiteSpace(finalId) && la != null)
            {
                var saved = GetLatestAnalysisSnapshot(specimenId)?.SettingsJson;
                var configChanged = LastAnalysisConfigurationChange();
                var overrideChanged = IdentificationRuleOverrideChangedAt(specimenId);
                preferencesChanged = LabSettings.ClinicalSettingsDiffer(saved,
                        EffectiveAnalysisSettings(specimenId, Settings.Current).ClinicalSettingsJson()) ||
                    (configChanged != null && string.Compare(configChanged, la, StringComparison.Ordinal) > 0) ||
                    (overrideChanged != null && string.Compare(overrideChanged, la, StringComparison.Ordinal) > 0);
            }
            return AnalysisFreshness.Combine(reactionsChanged, preferencesChanged);
        }

        private static bool ReactionsChangedSinceAnalysis(string? reactionsUpdatedAt, string? lastAnalyzedAt)
        {
            if (reactionsUpdatedAt == null && lastAnalyzedAt == null) return false;
            if (reactionsUpdatedAt != null && lastAnalyzedAt == null) return true;
            if (reactionsUpdatedAt == null) return false;
            return string.Compare(reactionsUpdatedAt, lastAnalyzedAt, StringComparison.Ordinal) > 0;
        }

        public Dictionary<string, string> GetLatestSnapshotSettingsBySpecimen()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT specimen_id, settings_json
                FROM analysis_snapshots
                WHERE id IN (SELECT MAX(id) FROM analysis_snapshots GROUP BY specimen_id)";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r.IsDBNull(1)) continue;
                map[r.GetString(0)] = r.GetString(1);
            }
            return map;
        }

        // ── Specimen Antibodies ───────────────────────────────────────────────

        public void AddSpecimenAntibody(string specimenId, string antibody, double probability)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = "DELETE FROM specimen_antibodies WHERE specimen_id = $id AND antibody = $ab";
            cmd.Parameters.AddWithValue("$id", specimenId);
            cmd.Parameters.AddWithValue("$ab", antibody);
            cmd.ExecuteNonQuery();

            cmd.CommandText = @"
                INSERT INTO specimen_antibodies (specimen_id, antibody, probability)
                VALUES ($id, $ab, $prob)";
            cmd.Parameters.AddWithValue("$prob", probability);
            cmd.ExecuteNonQuery();
        }

        public List<SpecimenAntibody> GetSpecimenAntibodies(string specimenId)
        {
            var list = new List<SpecimenAntibody>();
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT id, specimen_id, antibody, probability FROM specimen_antibodies
                WHERE specimen_id = $id ORDER BY probability DESC";
            cmd.Parameters.AddWithValue("$id", specimenId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new SpecimenAntibody
                {
                    Id = r.GetInt32(0),
                    SpecimenId = r.GetString(1),
                    Antibody = r.GetString(2),
                    Probability = r.GetDouble(3)
                });
            return list;
        }

        public void ClearSpecimenAntibodies(string specimenId)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = "DELETE FROM specimen_antibodies WHERE specimen_id = $id";
            cmd.Parameters.AddWithValue("$id", specimenId);
            cmd.ExecuteNonQuery();
        }

        // ── Specimen Rule-outs ────────────────────────────────────────────────

        public void AddSpecimenRuleout(string specimenId, string antibody, int count)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT id FROM specimen_ruleouts WHERE specimen_id = $id AND antibody = $ab";
            cmd.Parameters.AddWithValue("$id", specimenId);
            cmd.Parameters.AddWithValue("$ab", antibody);
            var existingId = cmd.ExecuteScalar();
            if (existingId != null)
            {
                cmd.CommandText = "UPDATE specimen_ruleouts SET ruleout_count = $cnt WHERE id = $eid";
                cmd.Parameters.AddWithValue("$cnt", count);
                cmd.Parameters.AddWithValue("$eid", existingId);
            }
            else
            {
                cmd.CommandText = @"
                    INSERT INTO specimen_ruleouts (specimen_id, antibody, ruleout_count)
                    VALUES ($id, $ab, $cnt)";
                cmd.Parameters.AddWithValue("$cnt", count);
            }
            cmd.ExecuteNonQuery();
        }

        public List<SpecimenRuleout> GetSpecimenRuleouts(string specimenId)
        {
            var list = new List<SpecimenRuleout>();
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT id, specimen_id, antibody, ruleout_count FROM specimen_ruleouts
                WHERE specimen_id = $id ORDER BY antibody";
            cmd.Parameters.AddWithValue("$id", specimenId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new SpecimenRuleout
                {
                    Id = r.GetInt32(0),
                    SpecimenId = r.GetString(1),
                    Antibody = r.GetString(2),
                    RuleoutCount = r.GetInt32(3)
                });
            return list;
        }

        public void ClearSpecimenRuleouts(string specimenId)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = "DELETE FROM specimen_ruleouts WHERE specimen_id = $id";
            cmd.Parameters.AddWithValue("$id", specimenId);
            cmd.ExecuteNonQuery();
        }

        public void SaveAnalysisSnapshot(string specimenId, string softwareVersion, string settingsJson,
            string inputFingerprint, string? ruledOutJson, string? suspectedJson, string? acsJson,
            string? ruleEngineVersion = null, string? rulesJson = null, string? analyzedBy = null,
            string? absorptionJson = null, string? additionalTestingJson = null)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                INSERT INTO analysis_snapshots
                    (specimen_id, analyzed_at_utc, software_version, settings_json, input_fingerprint,
                     ruled_out_json, suspected_json, acs_json, rule_engine_version, rules_json, analyzed_by,
                     absorption_json, additional_testing_json)
                VALUES ($sid, $at, $ver, $settings, $fp, $ro, $sus, $acs, $rev, $rules, $by, $abs, $more)";
            cmd.Parameters.AddWithValue("$sid", specimenId);
            cmd.Parameters.AddWithValue("$at", DateTime.UtcNow.ToString("o"));
            cmd.Parameters.AddWithValue("$ver", softwareVersion);
            cmd.Parameters.AddWithValue("$settings", settingsJson);
            cmd.Parameters.AddWithValue("$fp", inputFingerprint);
            cmd.Parameters.AddWithValue("$ro", (object?)ruledOutJson ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$sus", (object?)suspectedJson ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$acs", (object?)acsJson ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$rev", (object?)ruleEngineVersion ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$rules", (object?)rulesJson ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$by",
                (object?)(string.IsNullOrWhiteSpace(analyzedBy) ? null : analyzedBy.Trim()) ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$abs", (object?)absorptionJson ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$more", (object?)additionalTestingJson ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }

        /// <summary>All analysis runs for a specimen, oldest first (time, operator, engine version only).</summary>
        public List<AnalysisSnapshot> GetAnalysisSnapshots(string specimenId)
        {
            var list = new List<AnalysisSnapshot>();
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT id, analyzed_at_utc, rule_engine_version, analyzed_by
                FROM analysis_snapshots WHERE specimen_id = $sid ORDER BY id";
            cmd.Parameters.AddWithValue("$sid", specimenId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new AnalysisSnapshot
                {
                    Id = r.GetInt64(0),
                    SpecimenId = specimenId,
                    AnalyzedAtUtc = r.GetString(1),
                    RuleEngineVersion = r.IsDBNull(2) ? null : r.GetString(2),
                    AnalyzedBy = r.IsDBNull(3) ? null : r.GetString(3),
                });
            return list;
        }

        public AnalysisSnapshot? GetLatestAnalysisSnapshot(string specimenId)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT id, specimen_id, analyzed_at_utc, software_version, settings_json, input_fingerprint,
                       ruled_out_json, suspected_json, acs_json, rule_engine_version, rules_json, analyzed_by,
                       absorption_json, additional_testing_json
                FROM analysis_snapshots
                WHERE specimen_id = $sid
                ORDER BY id DESC
                LIMIT 1";
            cmd.Parameters.AddWithValue("$sid", specimenId);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            return new AnalysisSnapshot
            {
                Id = r.GetInt64(0),
                SpecimenId = r.GetString(1),
                AnalyzedAtUtc = r.GetString(2),
                SoftwareVersion = r.GetString(3),
                SettingsJson = r.GetString(4),
                InputFingerprint = r.GetString(5),
                RuledOutJson = r.IsDBNull(6) ? null : r.GetString(6),
                SuspectedJson = r.IsDBNull(7) ? null : r.GetString(7),
                AcsJson = r.IsDBNull(8) ? null : r.GetString(8),
                RuleEngineVersion = r.FieldCount > 9 && !r.IsDBNull(9) ? r.GetString(9) : null,
                RulesJson = r.FieldCount > 10 && !r.IsDBNull(10) ? r.GetString(10) : null,
                AnalyzedBy = r.FieldCount > 11 && !r.IsDBNull(11) ? r.GetString(11) : null,
                AbsorptionJson = r.FieldCount > 12 && !r.IsDBNull(12) ? r.GetString(12) : null,
                AdditionalTestingJson = r.FieldCount > 13 && !r.IsDBNull(13) ? r.GetString(13) : null
            };
        }
    }
}

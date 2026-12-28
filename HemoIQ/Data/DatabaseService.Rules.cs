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
    /// <summary>Lab rule-out rules and the antigen list they validate against.</summary>
    public partial class DatabaseService
    {
        // ── Rules ─────────────────────────────────────────────────────────────

        /// <summary>Standard and warehouse antigens plus every extra antigen added to a panel.</summary>
        public List<string> GetKnownAntigens()
        {
            var list = new List<string>(AntigenConstants.AllKnownAntigens);
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT DISTINCT antigen_name FROM panel_extra_antigens";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var ag = r.GetString(0);
                if (!list.Contains(ag, StringComparer.Ordinal)) list.Add(ag);
            }
            return list;
        }

        public int AddRule(string name, string? description, string antibody,
            string? exceptionAntigen, bool heterozygousOk, int minRuleoutCount,
            bool separationExempt = false, string? separationExemptFrom = null)
        {
            Services.AccessControl.Demand(this, Services.Permission.ConfigureRules);
            antibody = Services.RuleValidation.NormalizeAntibody(antibody, GetKnownAntigens(), GetAllRules(), null);
            separationExemptFrom = NormalizeSeparationList(separationExempt, separationExemptFrom);
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                INSERT INTO rules (name, description, antibody, exception_antigen,
                                   heterozygous_ok, min_ruleout_count, separation_exempt, separation_exempt_from)
                VALUES ($name, $desc, $ab, $exc, $hetok, $min, $sep, $sepfrom);
                SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$name", name);
            cmd.Parameters.AddWithValue("$desc", (object?)description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ab", antibody);
            cmd.Parameters.AddWithValue("$exc", (object?)exceptionAntigen ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$hetok", heterozygousOk ? 1 : 0);
            cmd.Parameters.AddWithValue("$min", minRuleoutCount);
            cmd.Parameters.AddWithValue("$sep", separationExempt ? 1 : 0);
            cmd.Parameters.AddWithValue("$sepfrom", (object?)separationExemptFrom ?? DBNull.Value);
            var id = Convert.ToInt32(cmd.ExecuteScalar());
            AppendAudit("add_rule", "rule", id.ToString(), null,
                afterJson: RuleAuditJson(GetRule(id)));
            return id;
        }

        public List<Rule> GetAllRules()
        {
            var list = new List<Rule>();
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM rules ORDER BY name COLLATE NOCASE, rule_id";
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(ReadRule(r));
            return list;
        }

        public void UpdateRule(int ruleId, string name, string? description, string antibody,
            string? exceptionAntigen, bool heterozygousOk, int minRuleoutCount,
            bool separationExempt = false, string? separationExemptFrom = null, long? expectedRowVersion = null)
        {
            Services.AccessControl.Demand(this, Services.Permission.ConfigureRules);
            antibody = Services.RuleValidation.NormalizeAntibody(antibody, GetKnownAntigens(), GetAllRules(), ruleId);
            separationExemptFrom = NormalizeSeparationList(separationExempt, separationExemptFrom);
            RunInTransaction(() => UpdateRuleCore(ruleId, name, description, antibody, exceptionAntigen, heterozygousOk,
                minRuleoutCount, separationExempt, separationExemptFrom, expectedRowVersion));
        }

        private void UpdateRuleCore(int ruleId, string name, string? description, string antibody,
            string? exceptionAntigen, bool heterozygousOk, int minRuleoutCount,
            bool separationExempt, string? separationExemptFrom, long? expectedRowVersion)
        {
            EnsureRowVersion("rules", "rule_id", ruleId, expectedRowVersion, $"Rule #{ruleId.ToString(CultureInfo.InvariantCulture)}");
            var before = RuleAuditJson(GetRule(ruleId));
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                UPDATE rules SET name=$name, description=$desc, antibody=$ab,
                exception_antigen=$exc, heterozygous_ok=$hetok, min_ruleout_count=$min,
                separation_exempt=$sep, separation_exempt_from=$sepfrom
                WHERE rule_id=$id";
            cmd.Parameters.AddWithValue("$name", name);
            cmd.Parameters.AddWithValue("$desc", (object?)description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ab", antibody);
            cmd.Parameters.AddWithValue("$exc", (object?)exceptionAntigen ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$hetok", heterozygousOk ? 1 : 0);
            cmd.Parameters.AddWithValue("$min", minRuleoutCount);
            cmd.Parameters.AddWithValue("$sep", separationExempt ? 1 : 0);
            cmd.Parameters.AddWithValue("$sepfrom", (object?)separationExemptFrom ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$id", ruleId);
            cmd.ExecuteNonQuery();
            var after = RuleAuditJson(GetRule(ruleId));
            if (before != after)
                AppendAudit("update_rule", "rule", ruleId.ToString(), null, before, after);
        }

        public Rule? GetRule(int ruleId) => GetAllRules().FirstOrDefault(r => r.RuleId == ruleId);

        /// <summary>Every field that affects analysis, so an edit or delete keeps the old values.</summary>
        private static string? RuleAuditJson(Rule? r) => r == null ? null : JsonSerializer.Serialize(new
        {
            name = r.Name, description = r.Description, antibody = r.Antibody,
            exceptionAntigen = r.ExceptionAntigen, heterozygousOk = r.HeterozygousOk,
            minRuleoutCount = r.MinRuleoutCount, separationExempt = r.SeparationExempt,
            separationExemptFrom = r.SeparationExemptFrom,
        });

        /// <summary>
        /// Local time ("yyyy-MM-ddTHH:mm:ss", like last_analyzed_at) of the latest audited change
        /// to analysis rules or clinical Preferences, or null when there has been none.
        /// </summary>
        public string? LastAnalysisConfigurationChange()
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT MAX(occurred_at_utc) FROM audit_events
                WHERE action IN ('add_rule', 'update_rule', 'delete_rule', 'update_settings')";
            var v = cmd.ExecuteScalar() as string;
            if (string.IsNullOrEmpty(v) ||
                !DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var utc))
                return null;
            return utc.ToLocalTime().ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        }

        private static string? NormalizeSeparationList(bool exempt, string? list)
        {
            if (!exempt) return null;
            var parts = Services.MultipleAntibodySeparation.ParseAntigenList(list);
            return parts.Count == 0 ? null : string.Join(", ", parts);
        }

        public void DeleteRule(int ruleId, long? expectedRowVersion = null)
        {
            Services.AccessControl.Demand(this, Services.Permission.ConfigureRules);
            RunInTransaction(() =>
            {
                var before = RuleAuditJson(GetRule(ruleId));
                if (before == null) return;
                EnsureRowVersion("rules", "rule_id", ruleId, expectedRowVersion, $"Rule #{ruleId.ToString(CultureInfo.InvariantCulture)}");
                using var cmd = CreateCommand();
                cmd.CommandText = "DELETE FROM rules WHERE rule_id = $id";
                cmd.Parameters.AddWithValue("$id", ruleId);
                cmd.ExecuteNonQuery();
                AppendAudit("delete_rule", "rule", ruleId.ToString(), null, before, null);
            });
        }
    }
}

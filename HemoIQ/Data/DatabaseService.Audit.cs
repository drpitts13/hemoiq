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
    /// <summary>The audit log: appending entries and querying them.</summary>
    public partial class DatabaseService
    {
        public int CountAuditEvents(string action, string entityId)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM audit_events WHERE action = $a AND entity_id = $id";
            cmd.Parameters.AddWithValue("$a", action);
            cmd.Parameters.AddWithValue("$id", entityId);
            return Convert.ToInt32(cmd.ExecuteScalar());
        }

        /// <summary>
        /// Appends an audit entry. Once the audit hash chain exists (migration 2), the entry's
        /// <c>prev_hash</c> and <c>row_hash</c> are computed in the same transaction as the insert
        /// (<see cref="AuditChain"/>), so the chain never has a gap.
        /// </summary>
        public void AppendAudit(string action, string? entityType, string? entityId, string? reason,
            string? beforeJson = null, string? afterJson = null)
        {
            RunInTransaction(() =>
            {
                var at = DateTime.UtcNow.ToString("o");
                var op = Session.CurrentLogin;
                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = @"
                        INSERT INTO audit_events
                            (occurred_at_utc, operator, action, entity_type, entity_id, reason, before_json, after_json)
                        VALUES ($at, $op, $action, $type, $id, $reason, $before, $after)";
                    cmd.Parameters.AddWithValue("$at", at);
                    cmd.Parameters.AddWithValue("$op", op);
                    cmd.Parameters.AddWithValue("$action", action);
                    cmd.Parameters.AddWithValue("$type", (object?)entityType ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$id", (object?)entityId ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$reason", (object?)reason ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$before", (object?)beforeJson ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$after", (object?)afterJson ?? DBNull.Value);
                    cmd.ExecuteNonQuery();
                }
                if (!AuditChainEnabled()) return;

                long rowId;
                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = "SELECT last_insert_rowid()";
                    rowId = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                }
                string prev;
                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = "SELECT row_hash FROM audit_events WHERE id < $id ORDER BY id DESC LIMIT 1";
                    cmd.Parameters.AddWithValue("$id", rowId);
                    prev = cmd.ExecuteScalar() as string ?? "";
                }
                var entry = new AuditChainEntry
                {
                    Id = rowId, OccurredAtUtc = at, Operator = op, Action = action, EntityType = entityType,
                    EntityId = entityId, Reason = reason, BeforeJson = beforeJson, AfterJson = afterJson,
                };
                var rowHash = AuditChain.Hash(entry, prev);
                // The keyed hash (#23): HMAC of the chain hash under the current audit key, when there is one.
                var mac = AuditMacFor(rowId, rowHash);
                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = mac == null
                        ? "UPDATE audit_events SET prev_hash = $p, row_hash = $h WHERE id = $id"
                        : "UPDATE audit_events SET prev_hash = $p, row_hash = $h, row_hmac = $m WHERE id = $id";
                    cmd.Parameters.AddWithValue("$p", prev);
                    cmd.Parameters.AddWithValue("$h", rowHash);
                    if (mac != null) cmd.Parameters.AddWithValue("$m", mac);
                    cmd.Parameters.AddWithValue("$id", rowId);
                    cmd.ExecuteNonQuery();
                }
                OnOwnAuditEntry(rowId);
                if (IsSqlServer)
                {
                    // The audit sequence, in the same transaction (SQL Server never rolls identities back).
                    using var head = CreateCommand();
                    head.CommandText = $"UPDATE {SqlServerAuditHeadTable} SET last_id = $id WHERE id = 1 AND last_id < $id";
                    head.Parameters.AddWithValue("$id", rowId);
                    head.ExecuteNonQuery();
                }
            });
        }

        /// <summary>Whether audit_events has the hash-chain columns (false only while older migrations run).</summary>
        private bool? _auditChainEnabled;

        private bool AuditChainEnabled() =>
            _auditChainEnabled ??= GetColumnNames("audit_events").Contains("row_hash");

        /// <summary>Every audit row with its hash-chain columns, oldest first, for <see cref="AuditChain.Verify(DatabaseService)"/>.</summary>
        public List<AuditChainEntry> GetAuditChain()
        {
            var list = new List<AuditChainEntry>();
            var keyed = AuditHmacEnabled();
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT id, occurred_at_utc, operator, action, entity_type, entity_id, reason, before_json, after_json,
                       prev_hash, row_hash" + (keyed ? ", row_hmac" : "") + @"
                FROM audit_events ORDER BY id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new AuditChainEntry
                {
                    Id = r.GetInt64(0),
                    OccurredAtUtc = r.IsDBNull(1) ? "" : r.GetString(1),
                    Operator = r.IsDBNull(2) ? "" : r.GetString(2),
                    Action = r.IsDBNull(3) ? "" : r.GetString(3),
                    EntityType = r.IsDBNull(4) ? null : r.GetString(4),
                    EntityId = r.IsDBNull(5) ? null : r.GetString(5),
                    Reason = r.IsDBNull(6) ? null : r.GetString(6),
                    BeforeJson = r.IsDBNull(7) ? null : r.GetString(7),
                    AfterJson = r.IsDBNull(8) ? null : r.GetString(8),
                    PrevHash = r.IsDBNull(9) ? null : r.GetString(9),
                    RowHash = r.IsDBNull(10) ? null : r.GetString(10),
                    RowHmac = !keyed || r.IsDBNull(11) ? null : r.GetString(11),
                });
            return list;
        }

        /// <summary>
        /// The highest audit id ever issued (SQLite's AUTOINCREMENT counter; on SQL Server the
        /// audit_chain_head row, kept in the same transaction as each entry), 0 when none.
        /// </summary>
        public long GetAuditSequence()
        {
            using var cmd = CreateCommand();
            cmd.CommandText = Sql("SELECT seq FROM sqlite_sequence WHERE name = 'audit_events'",
                $"SELECT last_id FROM {SqlServerAuditHeadTable} WHERE id = 1");
            var value = cmd.ExecuteScalar();
            return value == null || value is DBNull ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Migration 2: adds the hash-chain columns and chains every existing entry once, oldest first.
        /// </summary>
        private void MigrateAuditHashChain()
        {
            var cols = GetColumnNames("audit_events");
            if (!cols.Contains("prev_hash"))
                ExecNonQuery("ALTER TABLE audit_events ADD COLUMN prev_hash TEXT");
            if (!cols.Contains("row_hash"))
                ExecNonQuery("ALTER TABLE audit_events ADD COLUMN row_hash TEXT");
            ChainUnhashedAuditEntries();
        }

        /// <summary>Chains every audit entry that has no hash yet, oldest first (migration 2, both providers).</summary>
        private void ChainUnhashedAuditEntries()
        {
            _auditChainEnabled = true;
            var prev = "";
            foreach (var e in GetAuditChain())
            {
                // Rows that already carry a hash keep it, so re-running this migration never rewrites
                // (and so never launders) an existing chain.
                if (!string.IsNullOrEmpty(e.RowHash))
                {
                    prev = e.RowHash;
                    continue;
                }
                var hash = AuditChain.Hash(e, prev);
                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = "UPDATE audit_events SET prev_hash = $p, row_hash = $h WHERE id = $id";
                    cmd.Parameters.AddWithValue("$p", prev);
                    cmd.Parameters.AddWithValue("$h", hash);
                    cmd.Parameters.AddWithValue("$id", e.Id);
                    cmd.ExecuteNonQuery();
                }
                prev = hash;
            }
        }

        /// <summary>Rule and clinical Preferences changes, oldest first.</summary>
        public List<AuditEvent> GetAnalysisConfigurationEvents() =>
            QueryAuditEvents("action IN ('add_rule', 'update_rule', 'delete_rule', 'update_settings')", _ => { });

        /// <summary>Audit events for one entity, oldest first.</summary>
        public List<AuditEvent> GetAuditEventsForEntity(string entityType, string entityId) =>
            QueryAuditEvents("entity_type = $type AND entity_id = $id", cmd =>
            {
                cmd.Parameters.AddWithValue("$type", entityType);
                cmd.Parameters.AddWithValue("$id", entityId);
            });

        private List<AuditEvent> QueryAuditEvents(string where, Action<DbCommand> bind)
        {
            var list = new List<AuditEvent>();
            using var cmd = CreateCommand();
            cmd.CommandText = $@"
                SELECT id, occurred_at_utc, operator, action, entity_type, entity_id, reason, before_json, after_json
                FROM audit_events
                WHERE {where}
                ORDER BY id";
            bind(cmd);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new AuditEvent
                {
                    Id = r.GetInt64(0),
                    OccurredAtUtc = r.GetString(1),
                    Operator = r.GetString(2),
                    Action = r.GetString(3),
                    EntityType = r.IsDBNull(4) ? null : r.GetString(4),
                    EntityId = r.IsDBNull(5) ? null : r.GetString(5),
                    Reason = r.IsDBNull(6) ? null : r.GetString(6),
                    BeforeJson = r.IsDBNull(7) ? null : r.GetString(7),
                    AfterJson = r.IsDBNull(8) ? null : r.GetString(8),
                });
            return list;
        }

        /// <summary>Audit events with any of the given actions, oldest first.</summary>
        public List<AuditEvent> GetAuditEventsByAction(params string[] actions)
        {
            var list = new List<AuditEvent>();
            if (actions.Length == 0) return list;
            using var cmd = CreateCommand();
            var names = actions.Select((a, i) => "$a" + i).ToList();
            cmd.CommandText = $@"
                SELECT id, occurred_at_utc, operator, action, entity_type, entity_id, reason, before_json, after_json
                FROM audit_events WHERE action IN ({string.Join(", ", names)}) ORDER BY id";
            for (int i = 0; i < actions.Length; i++) cmd.Parameters.AddWithValue(names[i], actions[i]);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new AuditEvent
                {
                    Id = r.GetInt64(0),
                    OccurredAtUtc = r.GetString(1),
                    Operator = r.GetString(2),
                    Action = r.GetString(3),
                    EntityType = r.IsDBNull(4) ? null : r.GetString(4),
                    EntityId = r.IsDBNull(5) ? null : r.GetString(5),
                    Reason = r.IsDBNull(6) ? null : r.GetString(6),
                    BeforeJson = r.IsDBNull(7) ? null : r.GetString(7),
                    AfterJson = r.IsDBNull(8) ? null : r.GetString(8),
                });
            return list;
        }

        /// <summary>
        /// Accessions of the specimens <paramref name="login"/> most recently changed (any audited
        /// specimen action), newest first. Read only; for the Home tab and the command palette.
        /// </summary>
        public List<string> GetRecentSpecimensForOperator(string login, int limit = 10)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(login) || limit <= 0) return list;
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT entity_id FROM audit_events
                WHERE operator = $op AND entity_type = 'specimen' AND entity_id IS NOT NULL AND entity_id <> ''
                GROUP BY entity_id
                ORDER BY MAX(id) DESC
                LIMIT $limit";
            cmd.Parameters.AddWithValue("$op", login);
            cmd.Parameters.AddWithValue("$limit", limit);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(0));
            return list;
        }

        public List<AuditEvent> GetAuditEvents(int limit = 500)
        {
            var list = new List<AuditEvent>();
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT id, occurred_at_utc, operator, action, entity_type, entity_id, reason, before_json, after_json
                FROM audit_events
                ORDER BY id DESC
                LIMIT $limit";
            cmd.Parameters.AddWithValue("$limit", limit);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new AuditEvent
                {
                    Id = r.GetInt64(0),
                    OccurredAtUtc = r.GetString(1),
                    Operator = r.GetString(2),
                    Action = r.GetString(3),
                    EntityType = r.IsDBNull(4) ? null : r.GetString(4),
                    EntityId = r.IsDBNull(5) ? null : r.GetString(5),
                    Reason = r.IsDBNull(6) ? null : r.GetString(6),
                    BeforeJson = r.IsDBNull(7) ? null : r.GetString(7),
                    AfterJson = r.IsDBNull(8) ? null : r.GetString(8)
                });
            }
            return list;
        }
    }
}

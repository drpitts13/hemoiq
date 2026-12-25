using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;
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

        public void AppendAudit(string action, string? entityType, string? entityId, string? reason,
            string? beforeJson = null, string? afterJson = null)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                INSERT INTO audit_events
                    (occurred_at_utc, operator, action, entity_type, entity_id, reason, before_json, after_json)
                VALUES ($at, $op, $action, $type, $id, $reason, $before, $after)";
            cmd.Parameters.AddWithValue("$at", DateTime.UtcNow.ToString("o"));
            cmd.Parameters.AddWithValue("$op", Session.CurrentLogin);
            cmd.Parameters.AddWithValue("$action", action);
            cmd.Parameters.AddWithValue("$type", (object?)entityType ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$id", (object?)entityId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$reason", (object?)reason ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$before", (object?)beforeJson ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$after", (object?)afterJson ?? DBNull.Value);
            cmd.ExecuteNonQuery();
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

        private List<AuditEvent> QueryAuditEvents(string where, Action<SqliteCommand> bind)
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

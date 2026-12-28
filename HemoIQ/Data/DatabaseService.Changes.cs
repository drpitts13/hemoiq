using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HemoIQ.Data.Providers;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>
    /// Live refresh for a shared SQL Server database (#21). Every clinically meaningful write appends an
    /// audit entry in the same transaction, so the audit sequence (<c>audit_chain_head.last_id</c>) is a
    /// change counter for the whole database: polling it is one cheap read, and the entries after the
    /// last one seen say exactly which records changed, by whom. Entries this connection wrote itself
    /// are left out. On SQLite (one workstation) polling returns nothing.
    /// </summary>
    public partial class DatabaseService : Repositories.IChangeFeed
    {
        /// <summary>At most this many changes are returned by one poll; the rest arrive at the next.</summary>
        public const int MaxChangesPerPoll = 500;

        private long? _lastSeenAuditId;
        private readonly HashSet<long> _ownAuditIds = new();

        /// <summary>Remembers an entry this connection wrote, so a poll does not report it as another workstation's change.</summary>
        private void OnOwnAuditEntry(long auditId)
        {
            if (!IsSqlServer) return;
            lock (_ownAuditIds)
            {
                _ownAuditIds.Add(auditId);
                if (_ownAuditIds.Count > 4 * MaxChangesPerPoll && _lastSeenAuditId is long seen)
                    _ownAuditIds.RemoveWhere(id => id <= seen);
            }
        }

        /// <summary>
        /// The audited changes other workstations made since the last poll (the first poll only sets the
        /// starting point and returns nothing). Read only. Always empty on SQLite.
        /// </summary>
        public IReadOnlyList<DatabaseChange> PollExternalChanges()
        {
            if (!IsSqlServer) return Array.Empty<DatabaseChange>();
            return RunExclusive(() =>
            {
                var head = GetAuditSequence();
                if (_lastSeenAuditId is not long last)
                {
                    _lastSeenAuditId = head;
                    return (IReadOnlyList<DatabaseChange>)Array.Empty<DatabaseChange>();
                }
                if (head <= last) return Array.Empty<DatabaseChange>();
                var list = new List<DatabaseChange>();
                var max = last;
                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = @"
                        SELECT id, action, entity_type, entity_id, operator, occurred_at_utc
                        FROM audit_events WHERE id > $last ORDER BY id LIMIT $limit";
                    cmd.Parameters.AddWithValue("$last", last);
                    cmd.Parameters.AddWithValue("$limit", MaxChangesPerPoll);
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        var id = r.GetInt64(0);
                        max = Math.Max(max, id);
                        list.Add(new DatabaseChange(id, r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                            r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? "" : r.GetString(4),
                            r.IsDBNull(5) ? "" : r.GetString(5)));
                    }
                }
                // A full page: continue from the last row read; otherwise everything up to the head was seen.
                _lastSeenAuditId = list.Count >= MaxChangesPerPoll ? max : Math.Max(head, max);
                lock (_ownAuditIds)
                {
                    var external = list.Where(c => !_ownAuditIds.Contains(c.AuditId)).ToList();
                    _ownAuditIds.RemoveWhere(id => id <= _lastSeenAuditId);
                    return (IReadOnlyList<DatabaseChange>)external;
                }
            });
        }
    }

    /// <summary>One audited change, as live refresh reports it (no before/after values).</summary>
    public sealed record DatabaseChange(long AuditId, string Action, string? EntityType, string? EntityId,
        string Operator, string OccurredAtUtc)
    {
        /// <summary>The local time of the change, "HH:mm", for messages.</summary>
        public string LocalTime =>
            DateTime.TryParse(OccurredAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var utc)
                ? utc.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)
                : OccurredAtUtc;
    }
}

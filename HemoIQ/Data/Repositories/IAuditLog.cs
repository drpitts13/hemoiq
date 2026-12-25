using System;
using System.Collections.Generic;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// The audit log: appending entries and reading them.
    /// Implemented by <see cref="DatabaseService"/>; depend on this narrower interface when a class
    /// needs only this area.
    /// </summary>
    public interface IAuditLog
    {
        int CountAuditEvents(string action, string entityId);

        void AppendAudit(string action, string? entityType, string? entityId, string? reason,
            string? beforeJson = null, string? afterJson = null);

        /// <summary>Rule and clinical Preferences changes, oldest first.</summary>
        List<AuditEvent> GetAnalysisConfigurationEvents();

        /// <summary>Audit events for one entity, oldest first.</summary>
        List<AuditEvent> GetAuditEventsForEntity(string entityType, string entityId);

        /// <summary>Audit events with any of the given actions, oldest first.</summary>
        List<AuditEvent> GetAuditEventsByAction(params string[] actions);

        List<AuditEvent> GetAuditEvents(int limit = 500);

        /// <summary>Every audit row with its hash-chain columns, oldest first.</summary>
        List<AuditChainEntry> GetAuditChain();

        /// <summary>The highest audit id ever issued (SQLite's AUTOINCREMENT counter), 0 when none.</summary>
        long GetAuditSequence();
        /// <summary>Accessions of the specimens a login most recently changed, newest first.</summary>
        List<string> GetRecentSpecimensForOperator(string login, int limit = 10);
    }
}

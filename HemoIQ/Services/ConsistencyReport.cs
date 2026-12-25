using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using HemoIQ.Data;

namespace HemoIQ.Services
{
    public sealed record ConsistencyReportResult(DateTime RunAt, IReadOnlyList<ConsistencyFinding> Findings, string Text);

    /// <summary>
    /// Runs <see cref="DataConsistencyCheck"/> on a schedule instead of only when someone opens the
    /// Worklist. Each scheduled run is recorded as a <c>data_consistency_check</c> audit entry with the
    /// number of findings, so the audit log shows the check ran even when nothing was wrong.
    /// Nothing is changed automatically; findings stay Worklist "Data inconsistency" items.
    /// </summary>
    public static class ConsistencyReport
    {
        public const string AuditAction = "data_consistency_check";
        public const int DefaultIntervalHours = 24;

        public static ConsistencyReportResult Run(DatabaseService db, DateTime now)
        {
            var findings = DataConsistencyCheck.Find(db.GetReactionRecords());
            // The tamper-evident audit log (#15): one finding when the hash chain is broken.
            if (AuditChain.Finding(AuditChain.Verify(db)) is ConsistencyFinding auditFinding)
                findings.Add(auditFinding);
            return new ConsistencyReportResult(now, findings, Format(findings, now));
        }

        public static string Format(IReadOnlyList<ConsistencyFinding> findings, DateTime now)
        {
            var sb = new StringBuilder();
            sb.AppendLine("HemoIQ data consistency report");
            sb.AppendLine($"Run: {now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}  ·  Software {SoftwareIdentity.Version}");
            sb.AppendLine("Checks stored reactions against their specimen and panel: grades on detached panels, " +
                          "grades for cells the panel lacks, and unrecognized grade values; and verifies the audit log's hash chain.");
            sb.AppendLine();
            if (findings.Count == 0)
            {
                sb.AppendLine("No inconsistencies found.");
                return sb.ToString();
            }
            sb.AppendLine($"{findings.Count} finding(s):");
            var n = 0;
            foreach (var f in findings)
            {
                sb.AppendLine();
                sb.AppendLine($"{++n}. {f.Title}");
                sb.AppendLine($"   {f.Detail}");
                sb.AppendLine($"   Action: {f.Action}");
            }
            return sb.ToString();
        }

        /// <summary>Writes the audit entry for a run (findings count and up to 20 titles).</summary>
        public static void Record(DatabaseService db, ConsistencyReportResult result, bool scheduled)
        {
            db.AppendAudit(AuditAction, "database", null, null, afterJson: JsonSerializer.Serialize(new
            {
                findings = result.Findings.Count,
                scheduled,
                titles = result.Findings.Take(20).Select(f => f.Title).ToArray(),
            }));
        }

        /// <summary>When the check last ran (UTC), from the audit log; null when it never ran.</summary>
        public static DateTime? LastRunUtc(DatabaseService db)
        {
            var last = db.GetAuditEventsByAction(AuditAction).LastOrDefault();
            return last != null && DateTime.TryParse(last.OccurredAtUtc, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)
                ? at : null;
        }

        public static bool IsDue(DateTime? lastRunUtc, DateTime nowUtc, int intervalHours = DefaultIntervalHours) =>
            lastRunUtc == null || nowUtc - lastRunUtc.Value >= TimeSpan.FromHours(Math.Max(1, intervalHours));

        /// <summary>Runs and records the check when the last run is older than the interval; otherwise null.</summary>
        public static ConsistencyReportResult? RunIfDue(DatabaseService db, DateTime nowUtc, int intervalHours = DefaultIntervalHours)
        {
            if (!IsDue(LastRunUtc(db), nowUtc, intervalHours)) return null;
            var result = Run(db, nowUtc.ToLocalTime());
            Record(db, result, scheduled: true);
            AppLog.Info($"Scheduled data consistency check: {result.Findings.Count} finding(s)");
            return result;
        }
    }
}

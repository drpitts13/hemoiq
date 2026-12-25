using System.Collections.Generic;
using System.Linq;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>
    /// The status-bar alert: expired and soon-expiring panel lots, open investigations that used
    /// an expired reagent, expiring specimens, and data inconsistencies, summarized from the
    /// Worklist items so the two never disagree. Empty <see cref="Text"/> means nothing to show.
    /// </summary>
    public sealed record ExpiryAlert(
        int ExpiredPanels,
        int ExpiringPanels,
        int ExpiringSpecimens,
        int ExpiredReagentUse,
        int DataIssues,
        string Text,
        string Detail,
        int BackupProblems = 0)
    {
        public bool Any => Text.Length > 0;
        /// <summary>Something that needs action now (expired lot or reagent use, a data issue, a failed backup), not only a warning.</summary>
        public bool Urgent => ExpiredPanels + ExpiredReagentUse + DataIssues + BackupProblems > 0;
    }

    public static class ExpiryAlerts
    {
        public static ExpiryAlert Summarize(IReadOnlyList<WorklistItem> items, int warningDays)
        {
            int Count(WorklistKind k) => items.Count(i => i.Kind == k);
            var expiredPanels = Count(WorklistKind.ExpiredPanel);
            var expiringPanels = Count(WorklistKind.ExpiringPanel);
            var expiringSpecimens = Count(WorklistKind.ExpiringSpecimen);
            var reagentUse = Count(WorklistKind.ExpiredReagentUse);
            var dataIssues = Count(WorklistKind.DataInconsistency);
            var backupProblems = Count(WorklistKind.BackupProblem);

            var parts = new List<string>();
            if (expiredPanels > 0) parts.Add($"{expiredPanels} expired lot{Plural(expiredPanels)}");
            if (expiringPanels > 0) parts.Add($"{expiringPanels} lot{Plural(expiringPanels)} expiring ≤{warningDays}d");
            if (reagentUse > 0) parts.Add($"{reagentUse} expired-reagent use");
            if (expiringSpecimens > 0) parts.Add($"{expiringSpecimens} specimen{Plural(expiringSpecimens)} expiring");
            if (dataIssues > 0) parts.Add($"{dataIssues} data issue{Plural(dataIssues)}");
            if (backupProblems > 0) parts.Add("backup failed or overdue");
            var text = parts.Count == 0 ? "" : "⚠ " + string.Join(" · ", parts);

            var detailLines = items
                .Where(i => i.Kind is WorklistKind.ExpiredPanel or WorklistKind.ExpiringPanel
                    or WorklistKind.ExpiredReagentUse or WorklistKind.ExpiringSpecimen or WorklistKind.DataInconsistency or WorklistKind.BackupProblem)
                .OrderBy(i => i.SortOrder)
                .Take(12)
                .Select(i => $"{i.KindLabel}: {i.Title} — {i.Detail}")
                .ToList();
            var more = detailLines.Count == 12 ? "\n…and more on the Worklist." : "";
            var detail = detailLines.Count == 0 ? "" : string.Join("\n", detailLines) + more + "\nClick to open the Worklist.";
            return new ExpiryAlert(expiredPanels, expiringPanels, expiringSpecimens, reagentUse, dataIssues, text, detail, backupProblems);
        }

        private static string Plural(int n) => n == 1 ? "" : "s";
    }
}

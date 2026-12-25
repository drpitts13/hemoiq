using System.Collections.Generic;
using System.Linq;
using HemoIQ.Localization;
using HemoIQ.Models;
using HemoIQ.Resources;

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

            // User-interface strings (#40): Resources/Strings.resx, Alert_*.
            var loc = LocalizedStrings.Instance;
            string Counted(int n, string one, string many, params object[] more) =>
                loc.Format(n == 1 ? one : many, new object[] { n }.Concat(more).ToArray());
            var parts = new List<string>();
            if (expiredPanels > 0) parts.Add(Counted(expiredPanels, nameof(Strings.Alert_ExpiredLotOne), nameof(Strings.Alert_ExpiredLotMany)));
            if (expiringPanels > 0) parts.Add(Counted(expiringPanels, nameof(Strings.Alert_ExpiringLotOne), nameof(Strings.Alert_ExpiringLotMany), warningDays));
            if (reagentUse > 0) parts.Add(loc.Format(nameof(Strings.Alert_ExpiredReagentUse), reagentUse));
            if (expiringSpecimens > 0) parts.Add(Counted(expiringSpecimens, nameof(Strings.Alert_ExpiringSpecimenOne), nameof(Strings.Alert_ExpiringSpecimenMany)));
            if (dataIssues > 0) parts.Add(Counted(dataIssues, nameof(Strings.Alert_DataIssueOne), nameof(Strings.Alert_DataIssueMany)));
            if (backupProblems > 0) parts.Add(Strings.Alert_BackupProblem);
            var text = parts.Count == 0 ? "" : "⚠ " + string.Join(" · ", parts);

            var detailLines = items
                .Where(i => i.Kind is WorklistKind.ExpiredPanel or WorklistKind.ExpiringPanel
                    or WorklistKind.ExpiredReagentUse or WorklistKind.ExpiringSpecimen or WorklistKind.DataInconsistency or WorklistKind.BackupProblem)
                .OrderBy(i => i.SortOrder)
                .Take(12)
                .Select(i => $"{i.KindLabel}: {i.Title} — {i.Detail}")
                .ToList();
            var more = detailLines.Count == 12 ? "\n" + Strings.Alert_DetailMore : "";
            var detail = detailLines.Count == 0 ? "" : string.Join("\n", detailLines) + more + "\n" + Strings.Alert_DetailClick;
            return new ExpiryAlert(expiredPanels, expiringPanels, expiringSpecimens, reagentUse, dataIssues, text, detail, backupProblems);
        }

    }
}

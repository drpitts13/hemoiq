using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    public enum NotificationKind
    {
        ExpiredLot,
        ExpiredReagentUse,
        BackupFailure,
        ConsistencyProblem,
        ExpiringLot,
        OverdueReview,
        OverdueTesting,
        UpdateAvailable,
    }

    /// <summary>
    /// One entry of the notifications centre. <see cref="Source"/> is the Worklist item it came from
    /// (opening the notification opens that item's screen); null for an available update.
    /// <see cref="Id"/> is stable while the underlying problem is the same, so a dismissal sticks
    /// until something new happens (a lot that expires, a new backup failure, a newer release).
    /// </summary>
    public sealed record AppNotification(string Id, NotificationKind Kind, string Title, string Detail, bool Urgent,
        WorklistItem? Source = null, string? UpdateVersion = null)
    {
        public string KindLabel => NotificationCentre.Label(Kind);
    }

    /// <summary>
    /// The notifications centre (round 2 #42): one list of expired and expiring panel lots, open work
    /// that used an expired reagent, overdue supervisor reviews and additional testing, backup
    /// failures, data consistency problems and an available update. It invents no alerts of its own:
    /// everything comes from the Worklist items (the same ones behind the status-bar alert and the
    /// Worklist) and the last update check, so the three never disagree.
    /// </summary>
    public static class NotificationCentre
    {
        public static NotificationKind? KindOf(WorklistKind kind) => kind switch
        {
            WorklistKind.ExpiredPanel => NotificationKind.ExpiredLot,
            WorklistKind.ExpiringPanel => NotificationKind.ExpiringLot,
            WorklistKind.ExpiredReagentUse => NotificationKind.ExpiredReagentUse,
            WorklistKind.AwaitingSupervisorReview => NotificationKind.OverdueReview,
            WorklistKind.OverdueAdditionalTesting => NotificationKind.OverdueTesting,
            WorklistKind.BackupProblem => NotificationKind.BackupFailure,
            WorklistKind.DataInconsistency => NotificationKind.ConsistencyProblem,
            _ => null,
        };

        public static bool IsUrgent(NotificationKind kind) =>
            kind is NotificationKind.ExpiredLot or NotificationKind.ExpiredReagentUse
                or NotificationKind.BackupFailure or NotificationKind.ConsistencyProblem;

        public static string Label(NotificationKind kind) => kind switch
        {
            NotificationKind.ExpiredLot => "Expired lot",
            NotificationKind.ExpiringLot => "Expiring lot",
            NotificationKind.ExpiredReagentUse => "Expired reagent used",
            NotificationKind.OverdueReview => "Review waiting",
            NotificationKind.OverdueTesting => "Testing overdue",
            NotificationKind.BackupFailure => "Backup",
            NotificationKind.ConsistencyProblem => "Data consistency",
            NotificationKind.UpdateAvailable => "Update available",
            _ => kind.ToString(),
        };

        /// <summary>
        /// The dismissal identity of a Worklist item. Lots, specimens and antigens identify most items;
        /// a backup failure or consistency finding also carries its text, so a new failure shows again.
        /// </summary>
        public static string IdFor(WorklistItem item)
        {
            var id = $"{item.Kind}|{item.PanelId}|{item.AccessionNumber}|{item.Antigen}|{item.Title}";
            if (item.Kind is WorklistKind.BackupProblem or WorklistKind.DataInconsistency)
                id += "|" + Hash(item.Detail);
            return id;
        }

        public static string UpdateId(string version) => "update|" + version;

        private static string Hash(string text) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text ?? "")))[..16];

        /// <summary>
        /// The notifications to show: urgent first, then by the Worklist order; dismissed ones left out
        /// (<paramref name="dismissed"/> is the signed-in user's list).
        /// </summary>
        public static List<AppNotification> Build(IEnumerable<WorklistItem> items, string? updateVersion, string? updateMessage,
            IReadOnlyCollection<string> dismissed)
        {
            var dismissedSet = dismissed as ISet<string> ?? new HashSet<string>(dismissed, StringComparer.Ordinal);
            var list = new List<(AppNotification Note, int Order)>();
            foreach (var item in items)
            {
                if (KindOf(item.Kind) is not NotificationKind kind) continue;
                var id = IdFor(item);
                if (dismissedSet.Contains(id)) continue;
                list.Add((new AppNotification(id, kind, item.Title, item.Detail, IsUrgent(kind), item), item.SortOrder));
            }
            if (!string.IsNullOrWhiteSpace(updateVersion))
            {
                var id = UpdateId(updateVersion);
                if (!dismissedSet.Contains(id))
                    list.Add((new AppNotification(id, NotificationKind.UpdateAvailable, $"HemoIQ {updateVersion} is available",
                        string.IsNullOrWhiteSpace(updateMessage) ? "Help > Check for Updates shows the details." : updateMessage!,
                        false, null, updateVersion), int.MaxValue));
            }
            return list
                .OrderByDescending(n => n.Note.Urgent)
                .ThenBy(n => n.Note.Kind)
                .ThenBy(n => n.Order)
                .ThenBy(n => n.Note.Title, StringComparer.Ordinal)
                .Select(n => n.Note)
                .ToList();
        }
    }
}

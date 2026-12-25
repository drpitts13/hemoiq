using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>A Worklist count card on Home; opening it shows only that category on the Worklist.</summary>
    public sealed record DashboardCategory(string Category, string Label, int Count);

    /// <summary>Investigations started, confirmed and awaiting supervisor review in a period.</summary>
    public sealed record DashboardPeriod(string Label, int Started, int Confirmed, int AwaitingReview);

    /// <summary>An alert line; <see cref="Category"/> is the Worklist category it opens, when any.</summary>
    public sealed record DashboardAlert(string Text, bool Urgent, string? Category);

    /// <summary>A specimen the signed-in user worked on recently.</summary>
    public sealed record DashboardSpecimen(string Accession, string Status, string FinalId);

    public sealed class HomeDashboardSnapshot
    {
        public IReadOnlyList<DashboardCategory> Categories { get; init; } = Array.Empty<DashboardCategory>();
        public DashboardPeriod Today { get; init; } = new("Today", 0, 0, 0);
        public DashboardPeriod Week { get; init; } = new("This week", 0, 0, 0);
        public bool ReviewRequired { get; init; }
        /// <summary>Confirmed and not yet reviewed, any date (when review is required).</summary>
        public int AwaitingReviewTotal { get; init; }
        /// <summary>Active investigations without a confirmed identification.</summary>
        public int OpenInvestigations { get; init; }
        public IReadOnlyList<DashboardAlert> Alerts { get; init; } = Array.Empty<DashboardAlert>();
        public IReadOnlyList<DashboardSpecimen> RecentSpecimens { get; init; } = Array.Empty<DashboardSpecimen>();
        public string Login { get; init; } = "";
    }

    /// <summary>
    /// The read-only Home dashboard (#34): work waiting by Worklist category, today's and this
    /// week's investigations, alerts and the signed-in user's recent specimens. Writes nothing.
    /// </summary>
    public static class HomeDashboard
    {
        public const int RecentSpecimenCount = 10;

        /// <summary>The consistency check is expected daily; an older last run is shown as a warning.</summary>
        public const int ConsistencyCheckWarnHours = 26;

        private static readonly Dictionary<string, string> CategoryLabels = new(StringComparer.Ordinal)
        {
            ["Incomplete"] = "Incomplete reactions",
            ["Stale"] = "Stale analyses",
            ["Expiring"] = "Expiring soon",
            ["Expired"] = "Expired",
            ["Review"] = "To review",
        };

        /// <summary>Monday of the week containing <paramref name="day"/>.</summary>
        public static DateTime WeekStart(DateTime day)
        {
            var offset = ((int)day.DayOfWeek + 6) % 7;
            return day.Date.AddDays(-offset);
        }

        public static IReadOnlyList<DashboardCategory> Categories(IReadOnlyList<WorklistItem> items) =>
            LabSettings.WorklistCategories
                .Select(c => new DashboardCategory(c, CategoryLabels.TryGetValue(c, out var l) ? l : c,
                    items.Count(i => LabSettings.WorklistCategory(i.Kind) == c)))
                .ToList();

        /// <summary>Started (received, or created when no received date), confirmed and awaiting review between two dates, inclusive. Cancelled investigations are left out.</summary>
        public static DashboardPeriod Period(string label, IEnumerable<Specimen> specimens, DateTime from, DateTime to, bool reviewRequired)
        {
            int started = 0, confirmed = 0, awaiting = 0;
            foreach (var s in specimens)
            {
                if (s.IsCancelled) continue;
                if (TryDate(s.ReceivedAt, out var received) || TryDate(s.CreatedDate, out received))
                    if (received.Date >= from.Date && received.Date <= to.Date) started++;
                if (s.HasFinalCall && TryDate(s.IdentifiedAt, out var identified)
                    && identified.Date >= from.Date && identified.Date <= to.Date)
                {
                    confirmed++;
                    if (reviewRequired && !s.IsReviewed) awaiting++;
                }
            }
            return new DashboardPeriod(label, started, confirmed, awaiting);
        }

        private static bool TryDate(string? text, out DateTime value) =>
            AntibodyAnalyticsService.TryParseIdentifiedAt(text, out value);

        public static IReadOnlyList<DashboardAlert> Alerts(IReadOnlyList<WorklistItem> items, int warningDays,
            DateTime? lastCheckUtc, DateTime nowUtc)
        {
            var alerts = new List<DashboardAlert>();
            void Add(int count, string text, bool urgent, string? category)
            {
                if (count > 0) alerts.Add(new DashboardAlert(text.Replace("{n}", count.ToString(CultureInfo.CurrentCulture)), urgent, category));
            }
            int Count(params WorklistKind[] kinds) => items.Count(i => kinds.Contains(i.Kind));

            Add(Count(WorklistKind.ExpiredPanel), "{n} panel lot(s) expired", true, "Expired");
            Add(Count(WorklistKind.ExpiredReagentUse), "{n} result(s) recorded with an expired reagent", true, "Review");
            Add(Count(WorklistKind.DataInconsistency), "{n} data consistency finding(s)", true, "Review");
            Add(Count(WorklistKind.ExpiringPanel), $"{{n}} panel lot(s) expire within {warningDays} day(s)", false, "Expiring");
            Add(Count(WorklistKind.ExpiredSpecimen), "{n} specimen(s) past their expiration date", false, "Expired");
            Add(Count(WorklistKind.ExpiringSpecimen), $"{{n}} specimen(s) expire within {warningDays} day(s)", false, "Expiring");
            Add(Count(WorklistKind.DuplicateLot, WorklistKind.UntypedPanel), "{n} panel data issue(s) (duplicate lot or untyped panel)", false, "Review");

            if (lastCheckUtc is not DateTime last)
                alerts.Add(new DashboardAlert("The data consistency check has not run yet (Tools > Data Consistency Report).", false, null));
            else
            {
                var age = nowUtc - last;
                var when = last.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                alerts.Add(new DashboardAlert(
                    $"Data consistency check last ran {when} ({Ago(age)})" +
                    (age > TimeSpan.FromHours(ConsistencyCheckWarnHours) ? ": overdue, run it from Tools." : "."),
                    false, null));
            }
            return alerts;
        }

        public static string Ago(TimeSpan age) =>
            age < TimeSpan.FromMinutes(1) ? "just now" :
            age < TimeSpan.FromHours(1) ? $"{(int)age.TotalMinutes} min ago" :
            age < TimeSpan.FromDays(1) ? $"{(int)age.TotalHours} h ago" :
            $"{(int)age.TotalDays} d ago";

        /// <summary>Reads everything the Home tab shows. Safe to call off the UI thread.</summary>
        public static HomeDashboardSnapshot Compute(DatabaseService db, IReadOnlyList<WorklistItem> items, LabSettings settings,
            DateTime now, string login)
        {
            var specimens = db.GetAllSpecimens();
            var today = now.Date;
            var review = settings.RequireSupervisorReview;
            var recent = new List<DashboardSpecimen>();
            foreach (var accession in db.GetRecentSpecimensForOperator(login, RecentSpecimenCount))
            {
                var s = specimens.FirstOrDefault(x => string.Equals(x.AccessionNumber, accession, StringComparison.Ordinal));
                if (s == null) continue; // deleted or purged
                recent.Add(new DashboardSpecimen(s.AccessionNumber, InvestigationStatusService.Compute(db, s).Label, s.FinalIdDisplay));
            }
            return new HomeDashboardSnapshot
            {
                Categories = Categories(items),
                Today = Period("Today", specimens, today, today, review),
                Week = Period("This week", specimens, WeekStart(today), today, review),
                ReviewRequired = review,
                AwaitingReviewTotal = review ? specimens.Count(s => !s.IsCancelled && s.HasFinalCall && !s.IsReviewed) : 0,
                OpenInvestigations = specimens.Count(s => s.IsActive && !s.IsCancelled && !s.HasFinalCall),
                Alerts = Alerts(items, settings.ExpirationWarningDays, ConsistencyReport.LastRunUtc(db), now.ToUniversalTime()),
                RecentSpecimens = recent,
                Login = login,
            };
        }
    }
}

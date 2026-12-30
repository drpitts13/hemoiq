using System.Collections.Generic;
using System.Linq;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    public sealed class InvestigationStep
    {
        public string Name { get; init; } = string.Empty;
        public bool Done { get; init; }
        public string Display => (Done ? "✓ " : "○ ") + Name;
    }

    public sealed class InvestigationStatus
    {
        public string Label { get; init; } = string.Empty;
        public string NextAction { get; init; } = string.Empty;
        public List<InvestigationStep> Steps { get; init; } = new();

        public string StepsDisplay => string.Join("   ", Steps.Select(s => s.Display));
        public string Summary => string.IsNullOrEmpty(NextAction) ? Label : $"{Label} — Next: {NextAction}";
    }

    /// <summary>
    /// Derives an investigation's status from recorded work (panels,
    /// reactions, analysis time, final call, audit). Nothing is stored, so the
    /// status cannot drift from the underlying records.
    /// </summary>
    public static class InvestigationStatusService
    {
        /// <summary>
        /// The issue time of the latest Clinical Identification report when it is older
        /// than the latest clear of the identification; otherwise null.
        /// </summary>
        public static string? ReportPredatesLastClear(DatabaseService db, string accession)
        {
            var events = db.GetAuditEventsForEntity("specimen", accession);
            var lastClear = events.LastOrDefault(e => e.Action == "clear_final_call");
            var lastReport = events.LastOrDefault(e => e.Action == "report_output" &&
                (e.AfterJson ?? "").Contains("\"ClinicalIdentification\""));
            if (lastClear == null || lastReport == null || lastReport.Id > lastClear.Id) return null;
            return System.DateTime.TryParse(lastReport.OccurredAtUtc, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AdjustToUniversal, out var utc)
                ? utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
                : lastReport.OccurredAtUtc;
        }

        public const string AwaitingPanel = "Awaiting panel";
        public const string TestingInProgress = "Testing in progress";
        public const string AnalysisNeeded = "Analysis needed";
        public const string AwaitingIdentification = "Awaiting identification";
        public const string AwaitingAdditionalTesting = "Awaiting additional testing";
        public const string AwaitingSupervisorReview = "Awaiting supervisor review";
        public const string Completed = "Completed";
        public const string Amended = "Amended";
        public const string Reopened = "Reopened";
        public const string InactiveIncomplete = "Inactive – not completed";
        public const string Cancelled = "Cancelled";

        public static InvestigationStatus Compute(DatabaseService db, Specimen s) =>
            Compute(db, s, AppSettings.Current.RequireSupervisorReview);

        public static InvestigationStatus Compute(DatabaseService db, Specimen s, bool requireReview) =>
            Compute(db, s, requireReview, null);

        /// <summary>
        /// The status with every setting read from <paramref name="settings"/> (supervisor review,
        /// Preferences drift, the receipt checklist's transfusion window): for an operation that took
        /// its own copy of the settings, such as the Worklist.
        /// </summary>
        public static InvestigationStatus Compute(DatabaseService db, Specimen s, LabSettings settings) =>
            Compute(db, s, settings.RequireSupervisorReview, settings);

        private static InvestigationStatus Compute(DatabaseService db, Specimen s, bool requireReview, LabSettings? settings)
        {
            var panels = db.GetSpecimenPanels(s.AccessionNumber);
            var incomplete = panels.Count == 0
                ? new List<string>()
                : db.GetIncompleteReactionPanels(s.AccessionNumber);
            var cleared = db.CountAuditEvents("clear_final_call", s.AccessionNumber);

            var hasPanel = panels.Count > 0;
            var reactionsDone = hasPanel && incomplete.Count == 0;
            var staleReason = AnalysisCurrency.StaleReason(s, db.LastAnalysisConfigurationChange(),
                settings == null ? db.SettingsDrifted(s) : db.SettingsDrifted(s, settings),
                s.HasFinalCall || s.LastAnalyzedAt == null ? null : db.IdentificationRuleOverrideChangedAt(s.AccessionNumber));
            var analysisCurrent = hasPanel && s.LastAnalyzedAt != null && staleReason == null;

            var receipt = settings == null ? ReceiptChecklist.Evaluate(db, s) : ReceiptChecklist.Evaluate(db, s, settings);
            var receiptComplete = ReceiptChecklist.RequiredComplete(receipt);
            var steps = new List<InvestigationStep>
            {
                new() { Name = "Received", Done = receiptComplete },
                new() { Name = "Panel attached", Done = hasPanel },
                new() { Name = "Reactions complete", Done = reactionsDone },
                new() { Name = "Analysis current", Done = analysisCurrent },
                new() { Name = "ID confirmed", Done = s.HasFinalCall },
            };
            if (requireReview)
                steps.Add(new InvestigationStep { Name = "Supervisor reviewed", Done = s.HasFinalCall && s.IsReviewed });

            if (s.IsCancelled)
                return new InvestigationStatus
                {
                    Label = Cancelled,
                    NextAction = $"Cancelled {s.CancelledAt}: {s.CancelReason}. The record is locked; reinstate it with a reason to continue.",
                    Steps = steps,
                };

            if (s.HasFinalCall && requireReview && !s.IsReviewed)
                return new InvestigationStatus
                {
                    Label = AwaitingSupervisorReview,
                    NextAction = $"A supervisor other than {s.IdentifiedBy ?? "the confirming technologist"} reviews the identification (Supervisor Review on the Specimens tab).",
                    Steps = steps,
                };

            if (s.HasFinalCall && cleared > 0 && ReportPredatesLastClear(db, s.AccessionNumber) is string issued)
                return new InvestigationStatus
                {
                    Label = Amended,
                    NextAction = $"Reissue the Clinical Identification report: the last one ({issued}) was issued before the identification was cleared and changed.",
                    Steps = steps,
                };

            if (s.HasFinalCall)
                return new InvestigationStatus
                {
                    Label = cleared > 0 ? Amended : Completed,
                    NextAction = cleared > 0
                        ? $"Identification was cleared {cleared} time(s) and confirmed again; see the audit log for reasons."
                        : string.Empty,
                    Steps = steps,
                };

            string label, next;
            if (!hasPanel)
            {
                label = AwaitingPanel;
                next = receiptComplete
                    ? "Attach a panel on the Specimens tab."
                    : "Complete receipt (" + string.Join(", ", receipt.Where(i => i.Required && !i.Done).Select(i => i.Name)) +
                      ") with Edit, then attach a panel on the Specimens tab.";
            }
            else if (!reactionsDone)
            {
                label = TestingInProgress;
                next = "Finish reactions: " + string.Join("; ", incomplete) + ".";
            }
            else if (!analysisCurrent)
            {
                label = AnalysisNeeded;
                next = s.LastAnalyzedAt == null
                    ? "Run analysis."
                    : $"{staleReason} Run analysis again.";
            }
            else if (db.GetLatestAnalysisSnapshot(s.AccessionNumber)?.AdditionalTesting is { Count: > 0 } needs)
            {
                label = AwaitingAdditionalTesting;
                next = string.Join(" ", needs) + " Test further, or review the analysis and record the identification.";
            }
            else
            {
                label = AwaitingIdentification;
                next = "Review the analysis and confirm or record the identification.";
            }

            if (cleared > 0)
            {
                next = $"A confirmed identification was cleared; current step: {label.ToLowerInvariant()}. {next}";
                label = Reopened;
            }
            if (!s.IsActive)
            {
                next = $"Specimen is inactive without a confirmed identification ({label.ToLowerInvariant()}). Reactivate it to continue, or leave it closed.";
                label = InactiveIncomplete;
            }
            return new InvestigationStatus { Label = label, NextAction = next, Steps = steps };
        }
    }
}

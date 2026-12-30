using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Data.Providers;

namespace HemoIQ.Data
{
    /// <summary>The Worklist: incomplete panels, expirations and other items needing attention.</summary>
    public partial class DatabaseService
    {
        // ── Worklist ──────────────────────────────────────────────────────────

        /// <summary>
        /// Linked panels whose untreated run (or first run) lacks grades for
        /// any cell, as "Panel name (entered/total)" or the bare name when no
        /// run exists. Empty when every linked panel is fully graded.
        /// </summary>
        public List<string> GetIncompleteReactionPanels(string accessionNumber, List<Panel>? panels = null)
        {
            var missing = new List<string>();
            foreach (var p in panels ?? GetSpecimenPanels(accessionNumber))
            {
                var runs = GetPanelRuns(accessionNumber, p.PanelId);
                var run = runs.FirstOrDefault(r => r.IsUntreated) ?? runs.FirstOrDefault();
                if (run == null)
                {
                    missing.Add(p.Name);
                    continue;
                }
                var cells = GetPanelCells(p.PanelId);
                var rxns = GetReactions(run.RunId).ToDictionary(r => r.CellNumber);
                int entered = 0;
                foreach (var cell in cells)
                {
                    if (!rxns.TryGetValue(cell.CellNumber, out var rxn)) continue;
                    if (HasEnteredGrade(rxn)) entered++;
                }
                if (entered == 0 || entered < cells.Count)
                    missing.Add($"{p.Name} ({entered}/{cells.Count})");
            }
            return missing;
        }

        public List<WorklistItem> GetWorklistItems(int expirationWarningDays = 14)
        {
            var items = new List<WorklistItem>();
            var today = DateTime.Now.Date;
            var horizon = today.AddDays(expirationWarningDays).ToString("yyyy-MM-dd");
            var todayStr = today.ToString("yyyy-MM-dd");
            // One copy of the settings for the whole build: a Preferences save part-way through must not
            // list some specimens under the old values and the rest under the new ones.
            var settings = Settings.Current.Clone();
            var currentSettingsJson = settings.ClinicalSettingsJson();
            var savedSettings = GetLatestSnapshotSettingsBySpecimen();
            // Round 3 #31: a specimen with its own identification rule is compared with that rule applied.
            var ruleOverrides = GetAllIdentificationRuleOverrides();
            var ruleOverrideChanges = GetIdentificationRuleOverrideChangeTimes();

            var configChanged = LastAnalysisConfigurationChange();
            // Read once (#48): three reads of a 50,000-specimen table were most of the Worklist's time.
            var allSpecimens = GetAllSpecimens();
            // The application refuses both orders (cancel with an ID, confirm when cancelled), so this
            // state only comes from older or imported data. Analytics leaves these records out.
            foreach (var s in allSpecimens.Where(s => s.IsCancelled && s.HasFinalCall))
                items.Add(new WorklistItem
                {
                    Kind = WorklistKind.InconsistentStatus,
                    KindLabel = "Inconsistent status",
                    Title = s.AccessionNumber,
                    Detail = $"Cancelled {s.CancelledAt} but still holds confirmed identification {s.FinalAntibodies}. " +
                             "Analytics does not count it. Reinstate and keep the identification, or clear it with a reason.",
                    UrgencyLabel = "Resolve",
                    SortOrder = 1,
                    AccessionNumber = s.AccessionNumber,
                    TargetTab = "Specimens",
                });
            foreach (var s in allSpecimens.Where(s => s.IsActive && !s.IsCancelled))
            {
                var panels = GetSpecimenPanels(s.AccessionNumber);
                if (!s.HasFinalCall)
                {
                    if (panels.Count == 0)
                    {
                        items.Add(new WorklistItem
                        {
                            Kind = WorklistKind.IncompleteReactions,
                            KindLabel = "Incomplete",
                            Title = s.AccessionNumber,
                            Detail = "No panel attached.",
                            UrgencyLabel = "Needs panel",
                            SortOrder = 1,
                            AccessionNumber = s.AccessionNumber,
                            TargetTab = "Specimens"
                        });
                    }
                    else
                    {
                        var missing = GetIncompleteReactionPanels(s.AccessionNumber, panels);
                        if (missing.Count > 0)
                        {
                            items.Add(new WorklistItem
                            {
                                Kind = WorklistKind.IncompleteReactions,
                                KindLabel = "Incomplete",
                                Title = s.AccessionNumber,
                                Detail = "Reactions not finished: " + string.Join("; ", missing),
                                UrgencyLabel = "Needs grades",
                                SortOrder = 1,
                                AccessionNumber = s.AccessionNumber,
                                TargetTab = "Reactions"
                            });
                        }
                    }

                    var drifted = !s.HasFinalCall && s.LastAnalyzedAt != null &&
                        savedSettings.TryGetValue(s.AccessionNumber, out var savedJson) &&
                        LabSettings.ClinicalSettingsDiffer(savedJson, ruleOverrides.TryGetValue(s.AccessionNumber, out var ruleOverride)
                            ? Services.IdentificationRuleOverrides.Apply(settings, ruleOverride).ClinicalSettingsJson()
                            : currentSettingsJson);
                    var staleReason = Services.AnalysisCurrency.StaleReason(s, configChanged, drifted,
                        ruleOverrideChanges.GetValueOrDefault(s.AccessionNumber));
                    var neverAnalyzed = s.LastAnalyzedAt == null && panels.Count > 0;
                    if (staleReason != null || neverAnalyzed)
                    {
                        items.Add(new WorklistItem
                        {
                            Kind = WorklistKind.StaleAnalysis,
                            KindLabel = "Stale analysis",
                            Title = s.AccessionNumber,
                            Detail = staleReason ?? "Never analyzed.",
                            UrgencyLabel = "Re-analyze",
                            SortOrder = 2,
                            AccessionNumber = s.AccessionNumber,
                            TargetTab = "Analysis"
                        });
                    }
                }

                if (Services.OverdueTesting.Item(this, s, settings.TurnaroundThresholdDays, DateTime.Now, settings)
                    is WorklistItem overdue)
                    items.Add(overdue);

                // Only specimens tested on a lot that has expired by now can have expired-reagent results.
                if ((!s.HasFinalCall || !s.IsReviewed) && panels.Any(p => p.IsExpired) &&
                    Services.ExpiredReagentCheck.Check(this, s.AccessionNumber) is { Count: > 0 } expired)
                {
                    items.Add(new WorklistItem
                    {
                        Kind = WorklistKind.ExpiredReagentUse,
                        KindLabel = "Expired reagent",
                        Title = s.AccessionNumber,
                        Detail = string.Join(" ", expired.Select(e =>
                            $"{e.Run.PanelName} ({e.Run.DisplayLabel}) recorded {e.RecordedOn}, lot expired {e.Expiration}.")) +
                                 " Review before relying on these results.",
                        UrgencyLabel = "Review",
                        SortOrder = 1,
                        AccessionNumber = s.AccessionNumber,
                        TargetTab = "Analysis",
                    });
                }

                if (s.HasFinalCall && !s.IsReviewed && settings.RequireSupervisorReview)
                {
                    items.Add(new WorklistItem
                    {
                        Kind = WorklistKind.AwaitingSupervisorReview,
                        KindLabel = "Supervisor review",
                        Title = s.AccessionNumber,
                        Detail = $"Confirmed {s.FinalAntibodies} by {s.IdentifiedBy ?? "—"} on {s.IdentifiedAt ?? "—"}; awaiting supervisor review." +
                                 (Services.ConfirmationOverrides.ForCurrentConfirmation(this, s.AccessionNumber) is { Count: > 0 } ov
                                     ? $" Confirmed past {ov.Count} warning(s): " + string.Join(" ", ov)
                                     : ""),
                        UrgencyLabel = "Needs review",
                        SortOrder = 3,
                        AccessionNumber = s.AccessionNumber,
                        TargetTab = "Specimens"
                    });
                }

                AddExpirationWorklistItem(items, s.ExpirationDate, today, todayStr, horizon,
                    isPanel: false, title: s.AccessionNumber, accession: s.AccessionNumber,
                    panelId: null, lotNumber: null);

                AddClinicalWorkflowItems(items, s, panels, settings);
            }
            items.AddRange(Services.CriticalResultCalls.WorklistItems(this,
                allSpecimens.Where(s => s.IsActive).ToList(), settings, DateTime.Now));

            items.AddRange(Services.TiterHistory.WorklistItems(this,
                allSpecimens.Where(s => s.IsActive && !s.IsCancelled).ToList(),
                Services.CriticalTiterTable.From(settings.CriticalTiters)));

            foreach (var (panel, antigen, cells) in FindUnverifiedAllNegativeExtraAntigens())
                items.Add(new WorklistItem
                {
                    Kind = WorklistKind.ExtraAntigenReview,
                    KindLabel = "Check typing",
                    Title = panel.Name,
                    Detail = $"Lot {panel.LotNumber}: {antigen} is negative on all {cells} cells. Extra antigens added before " +
                             "this check was introduced were filled in as negative automatically. Compare with the antigram, then " +
                             "Mark typing verified, or Edit the panel to correct or set NT.",
                    UrgencyLabel = "Verify",
                    SortOrder = 1,
                    PanelId = panel.PanelId,
                    Antigen = antigen,
                    TargetTab = "Panels",
                });

            var allPanels = GetAllPanels();
            foreach (var p in allPanels.Where(p => p.IsActive))
            {
                var cells = GetPanelCells(p.PanelId);
                var untyped = Services.PanelIntegrityCheck.UntypedCells(cells);
                if (untyped.Count == 0) continue;
                var total = cells.Count(c => !string.Equals(c.CellNumber, "AC", StringComparison.OrdinalIgnoreCase));
                items.Add(new WorklistItem
                {
                    Kind = WorklistKind.UntypedPanel,
                    KindLabel = "Untyped cells",
                    Title = p.Name,
                    Detail = Services.PanelIntegrityCheck.DescribeUntyped(p, untyped, total) +
                             " Edit the panel typing from the vendor antigram.",
                    UrgencyLabel = "Enter typing",
                    SortOrder = 1,
                    PanelId = p.PanelId,
                    TargetTab = "Panels",
                });
            }

            foreach (var group in Services.PanelIntegrityCheck.DuplicateLotGroups(allPanels))
            {
                var first = group.FirstOrDefault(g => g.IsActive) ?? group[0];
                items.Add(new WorklistItem
                {
                    Kind = WorklistKind.DuplicateLot,
                    KindLabel = "Duplicate lot",
                    Title = $"Lot {first.LotNumber!.Trim()}",
                    Detail = $"{group.Count} panels share this lot: {Services.PanelIntegrityCheck.DescribeDuplicates(group)}. " +
                             "Results may be recorded against the wrong copy. Keep one active, deactivate or correct the others.",
                    UrgencyLabel = "Resolve",
                    SortOrder = 2,
                    PanelId = first.PanelId,
                    TargetTab = "Panels",
                });
            }

            foreach (var f in Services.DataConsistencyCheck.Find(GetReactionRecords()))
                items.Add(new WorklistItem
                {
                    Kind = WorklistKind.DataInconsistency,
                    KindLabel = "Data inconsistency",
                    Title = f.Title,
                    Detail = f.Detail + " " + f.Action,
                    UrgencyLabel = "Resolve",
                    SortOrder = 1,
                    AccessionNumber = f.AccessionNumber,
                    PanelId = f.PanelId,
                    TargetTab = f.TargetTab,
                });

            foreach (var (title, detail) in Services.RuleValidation.Problems(GetAllRules(), GetKnownAntigens()))
                items.Add(new WorklistItem
                {
                    Kind = WorklistKind.RuleConflict,
                    KindLabel = "Rule problem",
                    Title = title,
                    Detail = detail,
                    UrgencyLabel = "Fix rule",
                    SortOrder = 1,
                    TargetTab = "Rules",
                });

            // Scheduled backups (#18): a failed or overdue backup is listed until a verified one is made.
            var backupStatus = Services.BackupService.Status(this, settings, DateTime.UtcNow);
            if (backupStatus.IsProblem)
                items.Add(new WorklistItem
                {
                    Kind = WorklistKind.BackupProblem,
                    KindLabel = "Backup",
                    Title = "Database backup failed or overdue",
                    Detail = backupStatus.Text + " Use Tools > Back Up Now, and check the backup folder in Preferences.",
                    UrgencyLabel = "Resolve",
                    SortOrder = 1,
                    TargetTab = "Worklist",
                });

            foreach (var p in allPanels.Where(p => p.IsActive))
            {
                AddExpirationWorklistItem(items, p.ExpirationDate, today, todayStr, horizon,
                    isPanel: true, title: p.Name, accession: null,
                    panelId: p.PanelId, lotNumber: p.LotNumber);
            }

            // Selected-cell inventory: active vials with stock left that are expired or about to expire.
            foreach (var v in GetSelectedCells(activeOnly: true).Where(v => v.VialCount > 0))
            {
                var before = items.Count;
                AddExpirationWorklistItem(items, v.ExpirationDate, today, todayStr, horizon,
                    isPanel: true, title: v.CellLabel, accession: null, panelId: null, lotNumber: v.LotNumber);
                if (items.Count == before) continue;
                var item = items[^1];
                var expired = item.Kind == WorklistKind.ExpiredPanel;
                item.KindLabel = expired ? "Expired selected cell" : "Expiring selected cell";
                item.Detail = $"{v.VialCount} vial(s){(string.IsNullOrWhiteSpace(v.Location) ? "" : $" in {v.Location}")}; " +
                              (expired ? $"expired {v.ExpirationDate}. Mark it expired in the selected-cell inventory." : $"expires {v.ExpirationDate}.");
            }

            return items
                .OrderBy(i => i.SortOrder)
                .ThenBy(i => i.Title)
                .ToList();
        }

        /// <summary>Round 2 #16 and #18: specimen age past the validity window and a required grid review not done.</summary>
        private void AddClinicalWorkflowItems(List<WorklistItem> items, Specimen s, List<Panel> panels, LabSettings settings)
        {
            if (s.HasFinalCall) return;
            if (Services.SpecimenAgeCheck.Warning(s, settings, DateTime.Now) is string age)
                items.Add(new WorklistItem
                {
                    Kind = WorklistKind.SpecimenAge,
                    KindLabel = "Specimen age",
                    Title = s.AccessionNumber,
                    Detail = age,
                    UrgencyLabel = "New specimen",
                    SortOrder = 1,
                    AccessionNumber = s.AccessionNumber,
                    TargetTab = "Specimens",
                });
            if (!settings.RequireGridReview || panels.Count == 0) return;
            if (Services.GridReviewService.GradeEnteredBy(this, s.AccessionNumber).Count == 0) return;
            var review = Services.GridReviewService.Status(this, s.AccessionNumber, settings);
            if (review.IsCurrent) return;
            items.Add(new WorklistItem
            {
                Kind = WorklistKind.GridReviewPending,
                KindLabel = "Grid review",
                Title = s.AccessionNumber,
                Detail = review.Text,
                UrgencyLabel = "Second review",
                SortOrder = 2,
                AccessionNumber = s.AccessionNumber,
                TargetTab = "Specimens",
            });
        }

        private static void AddExpirationWorklistItem(
            List<WorklistItem> items, string? expirationDate, DateTime today,
            string todayStr, string horizon, bool isPanel, string title,
            string? accession, int? panelId, string? lotNumber)
        {
            if (string.IsNullOrEmpty(expirationDate)) return;

            bool expired = string.Compare(expirationDate, todayStr, StringComparison.Ordinal) < 0;
            bool dueSoon = !expired &&
                string.Compare(expirationDate, horizon, StringComparison.Ordinal) <= 0;
            if (!expired && !dueSoon) return;

            int days = 0;
            if (DateTime.TryParse(expirationDate, out var expDate))
                days = (expDate.Date - today).Days;

            if (expired)
            {
                var ago = days < 0 ? $" ({-days} day(s) ago)" : "";
                items.Add(new WorklistItem
                {
                    Kind = isPanel ? WorklistKind.ExpiredPanel : WorklistKind.ExpiredSpecimen,
                    KindLabel = isPanel ? "Expired panel" : "Expired specimen",
                    Title = title,
                    Detail = isPanel
                        ? $"Lot {lotNumber ?? "N/A"} expired {expirationDate}{ago}."
                        : $"Expired {expirationDate}{ago}.",
                    UrgencyLabel = "Expired",
                    SortOrder = 0,
                    AccessionNumber = accession,
                    PanelId = panelId,
                    TargetTab = isPanel ? "Panels" : "Specimens"
                });
                return;
            }

            string when = days == 0
                ? $"Expires today ({expirationDate})."
                : $"Expires {expirationDate} ({days} day(s)).";
            items.Add(new WorklistItem
            {
                Kind = isPanel ? WorklistKind.ExpiringPanel : WorklistKind.ExpiringSpecimen,
                KindLabel = isPanel ? "Expiring panel" : "Expiring specimen",
                Title = title,
                Detail = isPanel ? $"Lot {lotNumber ?? "N/A"} — {when}" : when,
                UrgencyLabel = days == 0 ? "Today" : $"{days}d",
                SortOrder = isPanel ? 4 : 3,
                AccessionNumber = accession,
                PanelId = panelId,
                TargetTab = isPanel ? "Panels" : "Specimens"
            });
        }

        private static bool HasEnteredGrade(Reaction rxn) =>
            IsEntered(rxn.IS) || IsEntered(rxn.C37) || IsEntered(rxn.AHG);

        private static bool IsEntered(string v) =>
            !string.IsNullOrEmpty(v) && v != "NT";
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Views.Dialogs;

namespace HemoIQ.ViewModels
{
    /// <summary>
    /// The Final identification row on the Analysis tab: the suggested or confirmed call, Confirm ID
    /// with its stale-analysis, open-testing and separation warnings, and Clear with a reason.
    /// Bound from AnalysisView as <c>FinalId.*</c>.
    /// </summary>
    public sealed class FinalIdentificationViewModel : BaseViewModel
    {
        private readonly DatabaseService _db;
        private readonly AntibodyAnalyzer _analyzer;
        private readonly MainViewModel _main;
        private readonly Func<Specimen?> _specimen;
        private readonly Func<IReadOnlyCollection<SuspectedRow>> _suspected;
        private readonly Func<AcsEvaluation?> _acs;
        private readonly ISessionContext _session;

        public FinalIdentificationViewModel(DatabaseService db, AntibodyAnalyzer analyzer, MainViewModel main,
            Func<Specimen?> specimen, Func<IReadOnlyCollection<SuspectedRow>> suspected, Func<AcsEvaluation?> acs,
            ISessionContext? session = null)
        {
            _db = db;
            _session = session ?? db.Session;
            _analyzer = analyzer;
            _main = main;
            _specimen = specimen;
            _suspected = suspected;
            _acs = acs;
            ConfirmIdCommand = new RelayCommand(ConfirmId, () => _session.CanRecord && (_specimen() != null));
            ClearConfirmationCommand = new RelayCommand(ClearConfirmation, () => _session.CanRecord && (_specimen() != null));
        }

        public ICommand ConfirmIdCommand { get; }
        public ICommand ClearConfirmationCommand { get; }

        private string _finalAntibodiesText = string.Empty;
        public string FinalAntibodiesText
        {
            get => _finalAntibodiesText;
            set => SetField(ref _finalAntibodiesText, value);
        }

        private string _finalComment = string.Empty;
        public string FinalComment
        {
            get => _finalComment;
            set => SetField(ref _finalComment, value);
        }

        private string _identifiedBy = string.Empty;
        public string IdentifiedBy
        {
            get => _identifiedBy;
            set => SetField(ref _identifiedBy, value);
        }

        private string _finalCallStatus = "Final identification: not confirmed.";
        public string FinalCallStatus
        {
            get => _finalCallStatus;
            set => SetField(ref _finalCallStatus, value);
        }

        /// <summary>The confirmation (who/when) shown by the last <see cref="Load"/>, to detect a change made at another workstation.</summary>
        private string? _loadedIdentifiedAt;

        /// <summary>Shows the confirmed call, or for an unconfirmed specimen the suggested one.</summary>
        public void Load(Specimen? specimen)
        {
            _loadedIdentifiedAt = null;
            if (specimen == null)
            {
                FinalAntibodiesText = string.Empty;
                FinalComment = string.Empty;
                IdentifiedBy = string.Empty;
                FinalCallStatus = "Final identification: not confirmed.";
                return;
            }

            var fresh = _db.GetSpecimen(specimen.AccessionNumber) ?? specimen;
            _loadedIdentifiedAt = fresh.IdentifiedAt;
            if (fresh.HasFinalCall)
            {
                FinalAntibodiesText = fresh.FinalAntibodies ?? "";
                FinalComment = fresh.FinalComment ?? "";
                IdentifiedBy = fresh.IdentifiedBy ?? "";
                FinalCallStatus = $"Final identification: confirmed by {fresh.IdentifiedBy} on {fresh.IdentifiedAt}.";
            }
            else
            {
                var acs = _acs();
                var suspected = _suspected();
                FinalAntibodiesText = SuggestedFinalId(suspected, acs);
                FinalComment = "";
                IdentifiedBy = InitialsForUnconfirmed(AppSettings.Current.DefaultIdentifiedBy);
                FinalCallStatus = AcsFinalCallStatus(acs, suspected);
            }
        }

        /// <summary>The warning when the identification changed at another workstation since it was shown.</summary>
        public static string ConcurrencyConflictText(Specimen current)
        {
            ArgumentNullException.ThrowIfNull(current);
            var now = current.HasFinalCall
                ? $"It is now confirmed as {current.FinalAntibodies} by {current.IdentifiedBy} at {current.IdentifiedAt}."
                : "Its confirmed identification was cleared.";
            return $"The identification of {current.AccessionNumber} was changed at another workstation after this screen showed it. {now}\n\n" +
                   "Nothing was saved. The screen now shows the current state; review it before confirming again.";
        }

        public static string InitialsForUnconfirmed(string? defaultInitials) =>
            LabSettings.NormalizeInitials(defaultInitials);

        public static string SuggestedFinalId(IEnumerable<SuspectedRow> rows) =>
            SuggestedFinalId(rows, acs: null);

        public static string SuggestedFinalId(IEnumerable<SuspectedRow> rows, AcsEvaluation? acs)
        {
            if (acs?.IsEligible == true)
                return AntigenConstants.AcsResultText;
            return string.Join("; ", rows.Where(r => r.MeetsIdentificationRule).Select(r => r.Antibody));
        }

        public static string AcsFinalCallStatus(AcsEvaluation? acs, IEnumerable<SuspectedRow> rows)
        {
            if (acs?.IsEligible == true)
                return "Final identification: not confirmed. All clinically significant antibodies are ruled out — ACS is suggested.";
            if (acs?.IsEligibleWithException == true)
            {
                var names = string.Join(", ", acs.Exceptions.Select(e => e.Antibody));
                return $"Final identification: not confirmed. ACS is available with exception: {names} ≥95%.";
            }
            return rows.Any(r => r.MeetsIdentificationRule)
                ? "Final identification: not confirmed. Green rows meet the ID rule — add or edit, then confirm."
                : "Final identification: not confirmed. No antibody yet meets the ID rule. Double-click a row to add it.";
        }

        public static string AppendAntibodyToFinalId(string? current, string antibody) =>
            FinalAntibodyParser.Append(current, antibody);

        /// <summary>After an analysis run: offers ACS with exception when it applies and nothing is confirmed.</summary>
        public void OfferAcsException(AnalysisResult result)
        {
            var specimen = _specimen();
            if (specimen == null) return;
            var fresh = _db.GetSpecimen(specimen.AccessionNumber) ?? specimen;
            if (fresh.HasFinalCall) return;
            if (!result.Acs.IsEligibleWithException) return;

            if (MessageBox.Show(FinalIdentificationPrompts.AcsExceptionPrompt(result.Acs), "ACS with exception",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            FinalAntibodiesText = result.Acs.SuggestedCombinedResult;
            FinalComment = result.Acs.SuggestedComment;
        }

        private void ConfirmId()
        {
            var specimen = _specimen();
            if (specimen == null) return;
            var antibodies = FinalAntibodiesText.Trim();
            var initials = IdentifiedBy.Trim();
            if (string.IsNullOrWhiteSpace(antibodies))
            {
                MessageBox.Show("Enter the confirmed antibody identification.", "Validation",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(initials))
            {
                MessageBox.Show("Initials are required to confirm identification.", "Validation",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Shared database (#44): another workstation may have confirmed or cleared this
            // identification since it was shown here. The row version read now goes with the save,
            // so a change made while the prompts below are open is refused too.
            var current = _db.GetSpecimen(specimen.AccessionNumber);
            if (current != null && !string.Equals(current.IdentifiedAt, _loadedIdentifiedAt, StringComparison.Ordinal))
            {
                MessageBox.Show(ConcurrencyConflictText(current), "Confirm identification",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                Load(specimen);
                _main.SetStatus("Not confirmed: the identification was changed at another workstation.");
                return;
            }
            var expectedRowVersion = current?.RowVersion;

            var overrides = new List<string>();
            // The specimen read just now, not the one selected earlier: an analysis run since then (for example
            // Save & Analyze on the Reactions tab, which finishes in the background) must count (#44 UI test).
            var neverAnalyzed = (current ?? specimen).LastAnalyzedAt == null;
            var staleReason = neverAnalyzed ? null : _db.AnalysisStaleText(specimen.AccessionNumber);
            if (FinalIdentificationPrompts.ConfirmStalePrompt(staleReason, neverAnalyzed) is string staleWarning)
            {
                if (MessageBox.Show(staleWarning, "Analysis out of date",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                {
                    _main.SetStatus("Not confirmed: run analysis again first.");
                    return;
                }
                overrides.Add(ConfirmationOverrides.StaleAnalysis(staleReason, neverAnalyzed)!);
            }

            var openNeeds = neverAnalyzed ? null : _db.GetLatestAnalysisSnapshot(specimen.AccessionNumber)?.AdditionalTesting;
            if (ConfirmationOverrides.OpenTestingPrompt(openNeeds) is string openPrompt)
            {
                if (MessageBox.Show(openPrompt, "Testing still open",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                {
                    _main.SetStatus("Not confirmed: the analysis left testing open.");
                    return;
                }
                overrides.Add(ConfirmationOverrides.OpenTesting(openNeeds!));
            }

            var separation = AnalyzerCalls.Run(_analyzer, a => a.EvaluateFinalCall(specimen.AccessionNumber, antibodies));
            if (FinalIdentificationPrompts.SeparationShortfallMessage(separation) is string shortfall)
            {
                if (MessageBox.Show(shortfall + "\n\nConfirm this identification anyway?", "Multiple antibodies",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                {
                    _main.SetStatus("Not confirmed: the multiple-antibody separation criterion is not met.");
                    return;
                }
                overrides.Add(ConfirmationOverrides.SeparationShortfall(
                    separation.Where(e => !e.MeetsCriterion).Select(e => e.Antibody)));
            }

            // Electronic signature (#14): when the lab requires it, the Windows password last.
            if (_main.Reauth.Confirm(_db, $"confirm the identification for {specimen.AccessionNumber}",
                    "specimen", specimen.AccessionNumber) is { Allowed: false } refused)
            {
                if (refused.Message != null)
                    MessageBox.Show(refused.Message, "Confirm identification", MessageBoxButton.OK, MessageBoxImage.Warning);
                _main.SetStatus("Not confirmed: the Windows password was not verified.");
                return;
            }

            try
            {
                _db.SetSpecimenFinalCall(specimen.AccessionNumber, antibodies,
                    string.IsNullOrWhiteSpace(FinalComment) ? null : FinalComment.Trim(), initials,
                    overrides: overrides, expectedRowVersion: expectedRowVersion);
            }
            catch (RecordLockedException ex)
            {
                MessageBox.Show(ex.Message, "Confirm identification", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            catch (ConcurrencyConflictException ex)
            {
                MessageBox.Show(ex.Message, "Confirm identification", MessageBoxButton.OK, MessageBoxImage.Warning);
                Load(specimen);
                RefreshDependentTabs();
                _main.SetStatus("Not confirmed: the specimen was changed at another workstation.");
                return;
            }
            catch (Services.GridReviewRequiredException ex)
            {
                // Round 2 #16: the lab requires a second-technologist review of the current grid.
                MessageBox.Show(ex.Message, "Confirm identification", MessageBoxButton.OK, MessageBoxImage.Warning);
                _main.SetStatus("Not confirmed: the reaction grid needs a second-technologist review (Specimens > Second grid review).");
                return;
            }
            RememberInitials(initials);
            Load(specimen);
            RefreshDependentTabs();
            _main.SetStatus($"Identification confirmed for {specimen.AccessionNumber}.");
        }

        private void ClearConfirmation()
        {
            var specimen = _specimen();
            if (specimen == null) return;
            var reasonDlg = new ReasonDialog(
                "Enter the reason for clearing the confirmed identification. This is recorded in the audit log.");
            if (reasonDlg.ShowDialog() != true) return;
            try
            {
                _db.ClearSpecimenFinalCall(specimen.AccessionNumber, reasonDlg.Reason);
            }
            catch (UnauthorizedAccessException ex)
            {
                MessageBox.Show(ex.Message, "Clear identification", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            FinalComment = string.Empty;
            Load(specimen);
            RefreshDependentTabs();
            _main.SetStatus("Confirmed identification cleared.");
        }

        private void RefreshDependentTabs()
        {
            _main.SpecimensVM.Refresh();
            _main.ReportsVM.Refresh();
            _main.AnalyticsVM.Refresh();
            _main.WorklistVM.Refresh();
        }

        private static void RememberInitials(string initials)
        {
            var normalized = LabSettings.NormalizeInitials(initials);
            if (string.IsNullOrEmpty(normalized)) return;
            if (AppSettings.Current.DefaultIdentifiedBy == normalized) return;
            AppSettings.Current.DefaultIdentifiedBy = normalized;
            SettingsService.Save();
        }
    }
}

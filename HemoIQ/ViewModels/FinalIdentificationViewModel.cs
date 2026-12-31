using HemoIQ.Resources;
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

        private string _finalCallStatus = Strings.FinalIdentification_Msg_FinalIdentificationNotConfirmed;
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
                FinalCallStatus = Strings.FinalIdentification_Msg_FinalIdentificationNotConfirmed;
                return;
            }

            var fresh = _db.GetSpecimen(specimen.AccessionNumber) ?? specimen;
            _loadedIdentifiedAt = fresh.IdentifiedAt;
            if (fresh.HasFinalCall)
            {
                FinalAntibodiesText = fresh.FinalAntibodies ?? "";
                FinalComment = fresh.FinalComment ?? "";
                IdentifiedBy = fresh.IdentifiedBy ?? "";
                FinalCallStatus = Strings.Format(nameof(Strings.FinalIdentification_Msg_FinalIdentificationConfirmed), fresh.IdentifiedBy, fresh.IdentifiedAt);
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
                ? Strings.Format(nameof(Strings.FinalIdentification_Msg_NowConfirmed), current.FinalAntibodies, current.IdentifiedBy, current.IdentifiedAt)
                : Strings.FinalIdentification_Msg_ItsConfirmedIdentificationWasCleared;
            return Strings.Format(nameof(Strings.FinalIdentification_Msg_IdentificationWasChangedAnotherWorkstationAfter), current.AccessionNumber, now) +
                   Strings.FinalIdentification_Msg_NothingWasSavedScreenNowShows;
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
                return Strings.FinalIdentification_Msg_FinalIdentificationNotConfirmedAllClinically;
            if (acs?.IsEligibleWithException == true)
            {
                var names = string.Join(", ", acs.Exceptions.Select(e => e.Antibody));
                return Strings.Format(nameof(Strings.FinalIdentification_Msg_FinalIdentificationNotConfirmedACSAvailable), names);
            }
            return rows.Any(r => r.MeetsIdentificationRule)
                ? Strings.FinalIdentification_Msg_FinalIdentificationNotConfirmedGreenRows
                : Strings.FinalIdentification_Msg_FinalIdentificationNotConfirmedNoAntibody;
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

            if (MessageBox.Show(FinalIdentificationPrompts.AcsExceptionPrompt(result.Acs), Strings.FinalIdentification_Msg_ACSException,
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
                MessageBox.Show(Strings.FinalIdentification_Msg_EnterConfirmedAntibodyIdentification, Strings.FinalIdentification_Msg_Validation,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(initials))
            {
                MessageBox.Show(Strings.FinalIdentification_Msg_InitialsRequiredConfirmIdentification, Strings.FinalIdentification_Msg_Validation,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Shared database (#44): another workstation may have confirmed or cleared this
            // identification since it was shown here. The row version read now goes with the save,
            // so a change made while the prompts below are open is refused too.
            var current = _db.GetSpecimen(specimen.AccessionNumber);
            if (current != null && !string.Equals(current.IdentifiedAt, _loadedIdentifiedAt, StringComparison.Ordinal))
            {
                MessageBox.Show(ConcurrencyConflictText(current), Strings.FinalIdentification_Msg_ConfirmIdentification,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                Load(specimen);
                _main.SetStatus(Strings.FinalIdentification_Msg_NotConfirmedIdentificationWasChangedAnother);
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
                if (MessageBox.Show(staleWarning, Strings.FinalIdentification_Msg_AnalysisOutDate,
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                {
                    _main.SetStatus(Strings.FinalIdentification_Msg_NotConfirmedRunAnalysisAgainFirst);
                    return;
                }
                overrides.Add(ConfirmationOverrides.StaleAnalysis(staleReason, neverAnalyzed)!);
            }

            var openNeeds = neverAnalyzed ? null : _db.GetLatestAnalysisSnapshot(specimen.AccessionNumber)?.AdditionalTesting;
            if (ConfirmationOverrides.OpenTestingPrompt(openNeeds) is string openPrompt)
            {
                if (MessageBox.Show(openPrompt, Strings.FinalIdentification_Msg_TestingStillOpen,
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                {
                    _main.SetStatus(Strings.FinalIdentification_Msg_NotConfirmedAnalysisLeftTestingOpen);
                    return;
                }
                overrides.Add(ConfirmationOverrides.OpenTesting(openNeeds!));
            }

            var separation = AnalyzerCalls.Run(_analyzer, a => a.EvaluateFinalCall(specimen.AccessionNumber, antibodies));
            if (FinalIdentificationPrompts.SeparationShortfallMessage(separation) is string shortfall)
            {
                if (MessageBox.Show(shortfall + Strings.FinalIdentification_Msg_ConfirmIdentificationAnyway, Strings.FinalIdentification_Msg_MultipleAntibodies,
                        MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                {
                    _main.SetStatus(Strings.FinalIdentification_Msg_NotConfirmedMultipleAntibodySeparationCriterion);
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
                    MessageBox.Show(refused.Message, Strings.FinalIdentification_Msg_ConfirmIdentification, MessageBoxButton.OK, MessageBoxImage.Warning);
                _main.SetStatus(Strings.FinalIdentification_Msg_NotConfirmedWindowsPasswordWasNot);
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
                MessageBox.Show(ex.Message, Strings.FinalIdentification_Msg_ConfirmIdentification, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            catch (ConcurrencyConflictException ex)
            {
                MessageBox.Show(ex.Message, Strings.FinalIdentification_Msg_ConfirmIdentification, MessageBoxButton.OK, MessageBoxImage.Warning);
                Load(specimen);
                RefreshDependentTabs();
                _main.SetStatus(Strings.FinalIdentification_Msg_NotConfirmedSpecimenWasChangedAnother);
                return;
            }
            catch (Services.GridReviewRequiredException ex)
            {
                // Round 2 #16: the lab requires a second-technologist review of the current grid.
                MessageBox.Show(ex.Message, Strings.FinalIdentification_Msg_ConfirmIdentification, MessageBoxButton.OK, MessageBoxImage.Warning);
                _main.SetStatus(Strings.FinalIdentification_Msg_NotConfirmedReactionGridNeedsSecond);
                return;
            }
            RememberInitials(initials);
            Load(specimen);
            RefreshDependentTabs();
            _main.SetStatus(Strings.Format(nameof(Strings.FinalIdentification_Msg_IdentificationConfirmed), specimen.AccessionNumber));
        }

        private void ClearConfirmation()
        {
            var specimen = _specimen();
            if (specimen == null) return;
            var reasonDlg = new ReasonDialog(
                Strings.FinalIdentification_Msg_EnterReasonClearingConfirmedIdentificationRecord);
            if (reasonDlg.ShowDialog() != true) return;
            try
            {
                _db.ClearSpecimenFinalCall(specimen.AccessionNumber, reasonDlg.Reason);
            }
            catch (UnauthorizedAccessException ex)
            {
                MessageBox.Show(ex.Message, Strings.FinalIdentification_Msg_ClearIdentification, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            FinalComment = string.Empty;
            Load(specimen);
            RefreshDependentTabs();
            _main.SetStatus(Strings.FinalIdentification_Msg_ConfirmedIdentificationCleared);
        }

        /// <summary>Raised after Confirm ID or Clear changed the stored final call, so the screen can refresh what depends on it.</summary>
        public event Action? FinalCallChanged;

        private void RefreshDependentTabs()
        {
            FinalCallChanged?.Invoke();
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

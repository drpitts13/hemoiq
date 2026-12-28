using HemoIQ.Resources;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    /// <summary>
    /// Clinical workflow on the Specimens tab (round 2 #11-20): the specimen-age warning, the
    /// antibody history card with evanescent antibodies highlighted, the transfusion requirements,
    /// the workup summary, and the commands that open the workup, the second grid review and the
    /// bench worksheet.
    /// </summary>
    public partial class SpecimensViewModel
    {
        /// <summary>Every antibody confirmed for the patient (#15).</summary>
        public ObservableCollection<AntibodyHistoryEntry> AntibodyHistory { get; } = new();

        private string? _specimenAgeWarning;
        /// <summary>The specimen is past the lab's validity window (#18); null otherwise.</summary>
        public string? SpecimenAgeWarning
        {
            get => _specimenAgeWarning;
            private set { if (SetField(ref _specimenAgeWarning, value)) OnPropertyChanged(nameof(HasSpecimenAgeWarning)); }
        }
        public bool HasSpecimenAgeWarning => !string.IsNullOrEmpty(SpecimenAgeWarning);

        private string _requirementsText = string.Empty;
        /// <summary>The patient's transfusion requirements (#14), one line.</summary>
        public string RequirementsText
        {
            get => _requirementsText;
            private set => SetField(ref _requirementsText, value);
        }

        private string _workupText = string.Empty;
        /// <summary>The clinical workup summary lines (#11-20).</summary>
        public string WorkupText
        {
            get => _workupText;
            private set => SetField(ref _workupText, value);
        }

        private bool _hasWorkupAlerts;
        /// <summary>True when something needs attention (age, uncalled result, warm auto, review, evanescent history), so the section opens.</summary>
        public bool HasWorkupAlerts
        {
            get => _hasWorkupAlerts;
            private set => SetField(ref _hasWorkupAlerts, value);
        }

        public string AntibodyHistoryHeader => AntibodyHistory.Count == 0
            ? Strings.Specimens_Msg_AntibodyHistoryCardNoneConfirmed
            : Strings.Format(nameof(Strings.Specimens_Msg_AntibodyHistoryCardAntibodyIesEvanescent), AntibodyHistory.Count, AntibodyHistory.Count(a => a.IsEvanescent));

        private ICommand? _openWorkupCommand;
        public ICommand OpenWorkupCommand => _openWorkupCommand ??= new RelayCommand(OpenWorkup, () => SelectedSpecimen != null);

        private ICommand? _gridReviewCommand;
        public ICommand GridReviewCommand => _gridReviewCommand ??= new RelayCommand(OpenGridReview,
            () => _session.CanRecord && SelectedSpecimen is { IsCancelled: false, HasFinalCall: false });

        private ICommand? _benchWorksheetCommand;
        public ICommand BenchWorksheetCommand => _benchWorksheetCommand ??= new RelayCommand(
            () => { if (SelectedSpecimen is { } s) _main.OpenSpecimenReport(s.AccessionNumber, Strings.Specimens_Msg_BenchWorksheet); },
            () => SelectedSpecimen != null);

        private void ClearClinicalWorkup()
        {
            AntibodyHistory.Clear();
            SpecimenAgeWarning = null;
            RequirementsText = string.Empty;
            WorkupText = string.Empty;
            HasWorkupAlerts = false;
            OnPropertyChanged(nameof(AntibodyHistoryHeader));
        }

        private void LoadClinicalWorkup(Specimen s)
        {
            ClearClinicalWorkup();
            try
            {
                var settings = AppSettings.Current;
                var now = System.DateTime.Now;
                foreach (var h in AntibodyHistoryCard.For(_db, s, settings.EvanescentAntigenList())) AntibodyHistory.Add(h);
                SpecimenAgeWarning = SpecimenAgeCheck.Warning(s, settings, now);
                RequirementsText = TransfusionRequirementList.Summary(TransfusionRequirementList.For(_db, s, settings)) +
                                   Strings.Specimens_Msg_ReviewListNotOrder;
                var lines = ClinicalWorkupSummary.Lines(_db, s, settings, now)
                    .Where(l => !l.StartsWith("Antibody history:", System.StringComparison.Ordinal) &&
                                !l.StartsWith("Transfusion requirements:", System.StringComparison.Ordinal) &&
                                !l.StartsWith("SPECIMEN AGE:", System.StringComparison.Ordinal))
                    .ToList();
                WorkupText = lines.Count == 0 ? Strings.Specimens_Msg_NoWorkupRecords : string.Join(System.Environment.NewLine, lines);
                HasWorkupAlerts = HasSpecimenAgeWarning || AntibodyHistory.Any(a => a.IsEvanescent) ||
                                  lines.Any(l => l.Contains("Not yet called", System.StringComparison.Ordinal) ||
                                                 l.StartsWith("Warm autoantibody", System.StringComparison.Ordinal) ||
                                                 l.Contains("REQUIRED", System.StringComparison.Ordinal));
            }
            catch (System.Exception ex) when (ex is System.InvalidOperationException or System.ArgumentException or System.Data.Common.DbException)
            {
                AppLog.Error("Clinical workup could not be loaded", ex);
                WorkupText = Strings.Specimens_Msg_ClinicalWorkupCouldNotLoaded + ex.Message;
            }
            OnPropertyChanged(nameof(AntibodyHistoryHeader));
        }

        private void OpenWorkup()
        {
            if (SelectedSpecimen is not { } s) return;
            var dlg = new Views.Dialogs.ClinicalWorkupDialog(_db, s, AppSettings.Current, _session.CanRecord)
            {
                Owner = Application.Current?.MainWindow,
            };
            dlg.ShowDialog();
            if (!dlg.Changed) return;
            ReloadSelected();
            _ = _main.WorklistVM.RefreshAsync();
        }

        private void OpenGridReview()
        {
            if (SelectedSpecimen is not { } s) return;
            var dlg = new Views.Dialogs.GridReviewDialog(_db, s.AccessionNumber, AppSettings.Current, _session.CanRecord)
            {
                Owner = Application.Current?.MainWindow,
            };
            dlg.ShowDialog();
            if (!dlg.Recorded) return;
            ReloadSelected();
            _ = _main.WorklistVM.RefreshAsync();
        }
    }
}

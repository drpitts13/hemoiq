using HemoIQ.Resources;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    /// <summary>
    /// Patient workflows on the Specimens tab: the titer history with its critical-titer banner,
    /// the prenatal / HDFN assessment, and the side-by-side comparison of investigations.
    /// </summary>
    public partial class SpecimensViewModel
    {
        public ObservableCollection<TiterHistoryEntry> TiterHistory { get; } = new();

        /// <summary>Raised after <see cref="TiterHistory"/> is reloaded, so the view can redraw its chart.</summary>
        public event System.EventHandler? TiterHistoryChanged;

        public ICommand RecordTiterCommand { get; }
        public ICommand DeleteTiterCommand { get; }
        public ICommand EditPrenatalCommand { get; }
        public ICommand CompareInvestigationsCommand { get; }

        private TiterHistoryEntry? _selectedTiter;
        public TiterHistoryEntry? SelectedTiter
        {
            get => _selectedTiter;
            set => SetField(ref _selectedTiter, value);
        }

        private string? _titerBanner;
        /// <summary>The critical-titer banner for the selected specimen, or null.</summary>
        public string? TiterBanner
        {
            get => _titerBanner;
            private set
            {
                if (SetField(ref _titerBanner, value)) OnPropertyChanged(nameof(HasTiterBanner));
            }
        }

        public bool HasTiterBanner => !string.IsNullOrEmpty(TiterBanner);

        public bool HasTiterHistory => TiterHistory.Count > 0;

        public string TiterHistoryHeader => TiterHistory.Count == 0
            ? Strings.Specimens_Msg_TiterHistoryNoneRecorded
            : Strings.Format(nameof(Strings.Specimens_Msg_TiterHistoryTiterSFlagged), TiterHistory.Count, TiterHistory.Count(t => t.IsFlagged));

        private string _prenatalText = string.Empty;
        /// <summary>The prenatal / HDFN assessment of the selected specimen.</summary>
        public string PrenatalText
        {
            get => _prenatalText;
            private set => SetField(ref _prenatalText, value);
        }

        private bool _isPrenatal;
        /// <summary>True when the specimen is from a pregnant patient or has a prenatal record.</summary>
        public bool IsPrenatal
        {
            get => _isPrenatal;
            private set => SetField(ref _isPrenatal, value);
        }

        private void ClearPatientWorkflows()
        {
            ClearClinicalWorkup();
            TiterHistory.Clear();
            SelectedTiter = null;
            TiterBanner = null;
            PrenatalText = string.Empty;
            IsPrenatal = false;
            OnPropertyChanged(nameof(HasTiterHistory));
            OnPropertyChanged(nameof(TiterHistoryHeader));
            TiterHistoryChanged?.Invoke(this, System.EventArgs.Empty);
        }

        private void LoadPatientWorkflows(Specimen s)
        {
            var settings = _main.Settings.Current;
            try
            {
                var history = Services.TiterHistory.ForPatient(_db, s, CriticalTiterTable.From(settings.CriticalTiters));
                foreach (var t in history) TiterHistory.Add(t);
                TiterBanner = Services.TiterHistory.Banner(history, s.AccessionNumber);
                var record = _db.GetPrenatalRecord(s.AccessionNumber);
                IsPrenatal = record != null || string.Equals(s.PregnancyStatus, "pregnant", System.StringComparison.OrdinalIgnoreCase);
                PrenatalText = record == null
                    ? Strings.Specimens_Msg_NoPrenatalDetailsRecordedUseEdit
                    : string.Join(System.Environment.NewLine, PrenatalAssessment.ForSpecimen(_db, s, settings) ?? new List<string>());
            }
            catch (System.Data.Common.DbException ex)
            {
                AppLog.Error("Titer history or prenatal assessment could not be loaded", ex);
                PrenatalText = Strings.Specimens_Msg_TiterHistoryPrenatalAssessmentCouldNot + ex.Message;
            }
            OnPropertyChanged(nameof(HasTiterHistory));
            OnPropertyChanged(nameof(TiterHistoryHeader));
            TiterHistoryChanged?.Invoke(this, System.EventArgs.Empty);
            LoadClinicalWorkup(s);
        }

        private void ReloadSelected()
        {
            var acc = SelectedSpecimen?.AccessionNumber;
            Refresh();
            if (acc != null && SelectedSpecimen?.AccessionNumber == acc) LoadSpecimenDetails();
        }

        private void RecordTiter()
        {
            if (SelectedSpecimen is not { } s) return;
            var offered = FinalAntibodyParser.Split(s.FinalAntibodies)
                .Concat(Antibodies.Select(a => a.Antibody))
                .Concat(TiterHistory.Select(t => t.Antibody))
                .Distinct(System.StringComparer.Ordinal).ToList();
            var dlg = new Views.Dialogs.TiterDialog(s.AccessionNumber, offered) { Owner = Application.Current?.MainWindow };
            if (dlg.ShowDialog() != true) return;
            try
            {
                _db.AddTiterResult(dlg.Result);
            }
            catch (System.Exception ex) when (ex is System.ArgumentException or System.InvalidOperationException or System.UnauthorizedAccessException)
            {
                MessageBox.Show(ex.Message, Strings.Specimens_Msg_RecordTiter, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _main.SetStatus(Strings.Format(nameof(Strings.Specimens_Msg_Titer1Recorded), dlg.Result.Antibody, dlg.Result.Titer, s.AccessionNumber));
            ReloadSelected();
            _ = _main.WorklistVM.RefreshAsync();
        }

        private void DeleteTiter()
        {
            if (SelectedTiter is not { TiterId: int id } t) return;
            var dlg = new Views.Dialogs.ReasonDialog(Strings.Format(nameof(Strings.Specimens_Msg_DeleteTiterGiveReason), t.Antibody, t.TiterDisplay, t.Method, t.Accession))
            {
                Owner = Application.Current?.MainWindow,
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                _db.DeleteTiterResult(id, dlg.Reason);
            }
            catch (System.Exception ex) when (ex is System.ArgumentException or System.InvalidOperationException or System.UnauthorizedAccessException)
            {
                MessageBox.Show(ex.Message, Strings.Specimens_Msg_DeleteTiter, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ReloadSelected();
            _ = _main.WorklistVM.RefreshAsync();
        }

        private void EditPrenatal()
        {
            if (SelectedSpecimen is not { } s) return;
            var dlg = new Views.Dialogs.PrenatalDialog(s.AccessionNumber, _db.GetPrenatalRecord(s.AccessionNumber))
            {
                Owner = Application.Current?.MainWindow,
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                _db.SavePrenatalRecord(dlg.Result);
            }
            catch (System.Exception ex) when (ex is System.ArgumentException or System.InvalidOperationException or System.UnauthorizedAccessException)
            {
                MessageBox.Show(ex.Message, Strings.Specimens_Msg_PrenatalDetails, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _main.SetStatus(Strings.Format(nameof(Strings.Specimens_Msg_PrenatalDetailsSaved), s.AccessionNumber));
            ReloadSelected();
        }

        private void CompareInvestigations()
        {
            if (SelectedSpecimen is not { } s) return;
            OpenComparison(_db, s);
        }

        /// <summary>Opens the read-only comparison window for the patient of <paramref name="specimen"/>.</summary>
        public static void OpenComparison(Data.DatabaseService db, Specimen specimen)
        {
            if (PatientHistory.NormalizeMrn(specimen.Mrn) == null)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Specimens_Msg_HasNoMRNSoThereNo), specimen.AccessionNumber),
                    Strings.Specimens_Msg_CompareInvestigations, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (db.GetSpecimensByMrn(specimen.Mrn!).Count < InvestigationComparison.MinColumns)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Specimens_Msg_PatientHasOnlyOneInvestigation), specimen.AccessionNumber),
                    Strings.Specimens_Msg_CompareInvestigations, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            new Views.Dialogs.CompareInvestigationsWindow(db, specimen) { Owner = Application.Current?.MainWindow }.Show();
        }
    }
}

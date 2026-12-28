using HemoIQ.Resources;
using HemoIQ.Services;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.ViewModels
{
    public partial class SpecimensViewModel : BaseViewModel
    {
        private readonly DatabaseService _db;
        private readonly MainViewModel _main;

        public ObservableCollection<Specimen> Specimens { get; } = new();
        public ObservableCollection<Panel> AllPanels { get; } = new();
        public ObservableCollection<Panel> LinkedPanels { get; } = new();
        public ObservableCollection<SpecimenAntibody> Antibodies { get; } = new();
        public ObservableCollection<SpecimenRuleout> Ruleouts { get; } = new();

        private Specimen? _selectedSpecimen;
        public Specimen? SelectedSpecimen
        {
            get => _selectedSpecimen;
            set
            {
                var previous = _selectedSpecimen?.AccessionNumber;
                if (!SetField(ref _selectedSpecimen, value)) return;
                var failed = LoadSpecimenDetails();
                if (!failed
                    && _main.SelectedTabIndex == 1
                    && !string.Equals(previous, _selectedSpecimen?.AccessionNumber, StringComparison.Ordinal))
                    AnnounceStatus();
            }
        }

        private Panel? _selectedLinkedPanel;
        public Panel? SelectedLinkedPanel
        {
            get => _selectedLinkedPanel;
            set => SetField(ref _selectedLinkedPanel, value);
        }

        private bool _showInactive = false;
        public bool ShowInactive
        {
            get => _showInactive;
            set { if (SetField(ref _showInactive, value)) ApplyFilter(); }
        }

        private string _listFilter = string.Empty;
        public string ListFilter
        {
            get => _listFilter;
            set { if (SetField(ref _listFilter, value)) ApplyFilter(); }
        }

        private string _patternEvidence = string.Empty;
        public string PatternEvidence
        {
            get => _patternEvidence;
            private set
            {
                if (SetField(ref _patternEvidence, value))
                    OnPropertyChanged(nameof(HasPatternEvidence));
            }
        }

        public bool HasPatternEvidence => !string.IsNullOrWhiteSpace(PatternEvidence);

        private string _ruleoutNote = "";
        public string RuleoutNote
        {
            get => _ruleoutNote;
            private set => SetField(ref _ruleoutNote, value);
        }

        public ICommand AddCommand { get; }
        public ICommand EditCommand { get; }
        public ICommand DeleteCommand { get; }
        public ICommand AttachPanelCommand { get; }
        public ICommand DetachPanelCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand EditPatientCommand { get; }
        public ICommand SupervisorReviewCommand { get; }
        public ICommand CancelInvestigationCommand { get; }
        public ICommand ReinstateInvestigationCommand { get; }
        public ICommand OpenReactionsCommand { get; }
        public ICommand OpenAnalysisCommand { get; }
        public ICommand OpenReportCommand { get; }

        /// <summary>Who is using the application; change commands are disabled while it may not record.</summary>
        private readonly ISessionContext _session;

        /// <param name="session">The session; the database's session when null.</param>
        public SpecimensViewModel(DatabaseService db, MainViewModel main, ISessionContext? session = null)
        {
            _db = db;
            _session = session ?? db.Session;
            _main = main;

            AddCommand = new RelayCommand(AddSpecimen, () => _session.CanRecord);
            CancelInvestigationCommand = new RelayCommand(CancelInvestigation,
                () => _session.CanRecord && (SelectedSpecimen is { IsCancelled: false, HasFinalCall: false }));
            ReinstateInvestigationCommand = new RelayCommand(ReinstateInvestigation,
                () => SelectedSpecimen is { IsCancelled: true });
            SupervisorReviewCommand = new RelayCommand(SupervisorReview,
                () => SelectedSpecimen is { HasFinalCall: true, IsReviewed: false });
            EditPatientCommand = new RelayCommand(EditPatient,
                () => _session.CanRecord && (!string.IsNullOrWhiteSpace(SelectedSpecimen?.Mrn)));
            EditCommand = new RelayCommand(EditSpecimen, () => _session.CanRecord && (SelectedSpecimen != null));
            DeleteCommand = new RelayCommand(DeleteSpecimen, () => _session.CanRecord && (SelectedSpecimen != null));
            AttachPanelCommand = new RelayCommand(AttachPanel, () => _session.CanRecord && (SelectedSpecimen != null));
            DetachPanelCommand = new RelayCommand(DetachPanel,
                () => _session.CanRecord && (SelectedSpecimen != null && SelectedLinkedPanel != null));
            RefreshCommand = new RelayCommand(Refresh);
            OpenReactionsCommand = new RelayCommand(OpenReactions, () => SelectedSpecimen != null);
            OpenAnalysisCommand = new RelayCommand(OpenAnalysis, () => SelectedSpecimen != null);
            OpenReportCommand = new RelayCommand(OpenReport, () => SelectedSpecimen != null);
            RecordTiterCommand = new RelayCommand(RecordTiter, () => _session.CanRecord && SelectedSpecimen is { IsCancelled: false });
            DeleteTiterCommand = new RelayCommand(DeleteTiter, () => _session.CanRecord && SelectedTiter?.TiterId != null);
            EditPrenatalCommand = new RelayCommand(EditPrenatal, () => _session.CanRecord && SelectedSpecimen is { IsCancelled: false });
            CompareInvestigationsCommand = new RelayCommand(CompareInvestigations, () => SelectedSpecimen != null);

            Refresh();
        }

        private List<Specimen> _allSpecimens = new();

        public void Refresh()
        {
            var selected = SelectedSpecimen?.AccessionNumber;
            _allSpecimens = _db.GetAllSpecimens();
            ApplyFilter(selected);
        }

        public void AnnounceStatus() =>
            _main.SetStatus(ScreenStatus.Specimens(Specimens.Count, SelectedSpecimen?.AccessionNumber));

        public void SelectSpecimen(string accessionNumber)
        {
            EnsureVisible(accessionNumber);
            SelectedSpecimen = Specimens.FirstOrDefault(s => s.AccessionNumber == accessionNumber)
                ?? SelectedSpecimen;
        }

        private void ApplyFilter(string? preferredAccession = null)
        {
            preferredAccession ??= SelectedSpecimen?.AccessionNumber;
            Specimens.Clear();
            foreach (var s in _allSpecimens)
            {
                if (!_showInactive && !s.IsActive) continue;
                if (!s.MatchesFilter(_listFilter)) continue;
                Specimens.Add(s);
            }
            SelectedSpecimen = Specimens.FirstOrDefault(s => s.AccessionNumber == preferredAccession)
                ?? Specimens.FirstOrDefault();
        }

        private void EnsureVisible(string accessionNumber)
        {
            var match = _allSpecimens.FirstOrDefault(s => s.AccessionNumber == accessionNumber);
            if (match == null) return;
            if (!_showInactive && !match.IsActive)
            {
                _showInactive = true;
                OnPropertyChanged(nameof(ShowInactive));
            }
            if (!match.MatchesFilter(_listFilter))
            {
                _listFilter = string.Empty;
                OnPropertyChanged(nameof(ListFilter));
            }
            ApplyFilter(accessionNumber);
        }

        public ObservableCollection<Services.TimelineEvent> Timeline { get; } = new();

        private Services.InvestigationStatus? _status;
        /// <summary>Derived investigation status for the selected specimen.</summary>
        public Services.InvestigationStatus? Status
        {
            get => _status;
            private set => SetField(ref _status, value);
        }

        private string _patientText = string.Empty;
        /// <summary>Permanent patient information for the selected specimen's MRN.</summary>
        public string PatientText
        {
            get => _patientText;
            private set => SetField(ref _patientText, value);
        }

        private void CancelInvestigation()
        {
            var s = SelectedSpecimen;
            if (s == null) return;
            var dlg = new Views.Dialogs.ReasonDialog(
                Strings.Format(nameof(Strings.Specimens_Msg_CancelInvestigationRecordKeptLockedLeaves), s.AccessionNumber) +
                Strings.Specimens_Msg_EnterReasonExampleMislabeledSpecimenHemolyzed);
            if (dlg.ShowDialog() != true) return;
            try
            {
                _db.CancelInvestigation(s.AccessionNumber, dlg.Reason);
                _main.SetStatus(Strings.Format(nameof(Strings.Specimens_Msg_InvestigationCancelled), s.AccessionNumber));
                NotifySpecimensChanged();
            }
            catch (System.Exception ex) when (ex is System.ArgumentException or System.InvalidOperationException or System.UnauthorizedAccessException)
            {
                MessageBox.Show(ex.Message, Strings.Specimens_Msg_CancelInvestigation, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ReinstateInvestigation()
        {
            var s = SelectedSpecimen;
            if (s == null) return;
            var dlg = new Views.Dialogs.ReasonDialog(
                Strings.Format(nameof(Strings.Specimens_Msg_ReinstateInvestigationCancelledEnterReason), s.AccessionNumber, s.CancelledAt, s.CancelReason));
            if (dlg.ShowDialog() != true) return;
            try
            {
                _db.ReinstateInvestigation(s.AccessionNumber, dlg.Reason);
                _main.SetStatus(Strings.Format(nameof(Strings.Specimens_Msg_InvestigationReinstated), s.AccessionNumber));
                NotifySpecimensChanged();
            }
            catch (System.Exception ex) when (ex is System.ArgumentException or System.InvalidOperationException or System.UnauthorizedAccessException)
            {
                MessageBox.Show(ex.Message, Strings.Specimens_Msg_ReinstateInvestigation, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void SupervisorReview()
        {
            var s = SelectedSpecimen;
            if (s == null) return;
            var dlg = new Views.Dialogs.ReasonDialog(
                Strings.Format(nameof(Strings.Specimens_Msg_SupervisorReviewConfirmed), s.AccessionNumber, s.FinalAntibodies, s.IdentifiedBy ?? "—") +
                Strings.Specimens_Msg_EnterYourInitialsYouMustNot);
            if (dlg.ShowDialog() != true) return;
            // Electronic signature (#14): when the lab requires it, the reviewer's Windows password.
            if (_main.Reauth.Confirm(_db, $"record the supervisor review of {s.AccessionNumber}",
                    "specimen", s.AccessionNumber) is { Allowed: false } refused)
            {
                if (refused.Message != null)
                    MessageBox.Show(refused.Message, Strings.Specimens_Msg_SupervisorReview, MessageBoxButton.OK, MessageBoxImage.Warning);
                _main.SetStatus(Strings.Specimens_Msg_SupervisorReviewNotRecordedWindowsPassword);
                return;
            }
            try
            {
                _db.SetSpecimenSupervisorReview(s.AccessionNumber, dlg.Reason);
                _main.SetStatus(Strings.Format(nameof(Strings.Specimens_Msg_SupervisorReviewRecorded), s.AccessionNumber));
                NotifySpecimensChanged();
            }
            catch (System.Exception ex) when (ex is System.ArgumentException or System.InvalidOperationException or System.UnauthorizedAccessException)
            {
                MessageBox.Show(ex.Message, Strings.Specimens_Msg_SupervisorReview, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void EditPatient()
        {
            var mrn = SelectedSpecimen?.Mrn;
            if (string.IsNullOrWhiteSpace(mrn)) return;
            var existing = _db.GetPatient(mrn);
            var dlg = new Views.Dialogs.PatientDialog(mrn, existing);
            if (dlg.ShowDialog() != true) return;
            try
            {
                var edited = dlg.Result;
                edited.RowVersion = existing?.RowVersion; // checked again on save (#22)
                _db.SavePatient(edited);
                _main.SetStatus(Strings.Format(nameof(Strings.Specimens_Msg_PatientSaved), mrn));
                LoadSpecimenDetails();
            }
            catch (Data.ConcurrencyConflictException ex)
            {
                MessageBox.Show(ex.Message, Strings.Specimens_Msg_ChangedAnotherWorkstation, MessageBoxButton.OK, MessageBoxImage.Warning);
                LoadSpecimenDetails();
            }
            catch (System.Exception ex)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Specimens_Msg_ErrorSavingPatient), ex.Message), Strings.Specimens_Msg_Error,
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public static string FormatPatient(Patient? p, string? mrn)
        {
            if (string.IsNullOrWhiteSpace(mrn)) return Strings.Specimens_Msg_NoMRNRecorded;
            if (p == null) return Strings.Format(nameof(Strings.Specimens_Msg_NoPatientRecordMRNUseEdit), mrn);
            var lines = new System.Collections.Generic.List<string> { p.Display };
            lines.Add(Strings.Format(nameof(Strings.Specimens_Msg_AntigenNegativeUnits), Services.AntigenNegativeRequirement.Display(p.AntigenNegative)));
            lines.Add(Strings.Format(nameof(Strings.Specimens_Msg_TransfusionRequirements), p.TransfusionRequirements ?? "None recorded"));
            lines.Add(Strings.Format(nameof(Strings.Specimens_Msg_HPCTransplant), Services.TransplantDisplay.Text(p)));
            if (!string.IsNullOrWhiteSpace(p.BloodBankComments))
                lines.Add(Strings.Format(nameof(Strings.Specimens_Msg_BloodBankComments), p.BloodBankComments));
            return string.Join(System.Environment.NewLine, lines);
        }

        private string _datingText = string.Empty;
        /// <summary>Collection/receipt times and any specimen-dating review note.</summary>
        public string DatingText
        {
            get => _datingText;
            private set => SetField(ref _datingText, value);
        }

        private string _receiptText = string.Empty;
        /// <summary>Receipt checklist summary: complete, or what is missing.</summary>
        public string ReceiptText
        {
            get => _receiptText;
            private set => SetField(ref _receiptText, value);
        }

        private string _receiptDetail = string.Empty;
        /// <summary>Each missing receipt item and why it matters (tooltip).</summary>
        public string ReceiptDetail
        {
            get => _receiptDetail;
            private set => SetField(ref _receiptDetail, value);
        }

        private bool _receiptIncomplete;
        public bool ReceiptIncomplete
        {
            get => _receiptIncomplete;
            private set => SetField(ref _receiptIncomplete, value);
        }

        private string _eluateLinkText = string.Empty;
        /// <summary>"Eluate of X" for an eluate, or "Eluates: A, B" for a source specimen.</summary>
        public string EluateLinkText
        {
            get => _eluateLinkText;
            private set => SetField(ref _eluateLinkText, value);
        }

        private string _patientHistoryText = string.Empty;
        /// <summary>Other specimens with the same MRN, newest first.</summary>
        public string PatientHistoryText
        {
            get => _patientHistoryText;
            private set => SetField(ref _patientHistoryText, value);
        }

        private bool LoadSpecimenDetails()
        {
            PatientHistoryText = string.Empty;
            PatientText = string.Empty;
            Status = null;
            Timeline.Clear();
            LinkedPanels.Clear();
            Antibodies.Clear();
            Ruleouts.Clear();
            PatternEvidence = string.Empty;
            RuleoutNote = "";
            ClearPatientWorkflows();

            if (_selectedSpecimen == null) return false;
            var sid = _selectedSpecimen.AccessionNumber;

            foreach (var p in _db.GetSpecimenPanels(sid)) LinkedPanels.Add(p);
            var failed = LoadAnalysisSummary(sid);

            PatientText = FormatPatient(_db.GetPatient(_selectedSpecimen.Mrn), _selectedSpecimen.Mrn);
            Status = Services.InvestigationStatusService.Compute(_db, _selectedSpecimen);
            var times = Strings.Format(nameof(Strings.Specimens_Msg_CollectedReceived), _selectedSpecimen.CollectedAt ?? "not recorded", _selectedSpecimen.ReceivedAt ?? _selectedSpecimen.CreatedDate) +
                        (_selectedSpecimen.OriginDisplay.Length == 0 ? "" : $" {_selectedSpecimen.OriginDisplay}.");
            DatingText = Services.SpecimenDating.Check(_selectedSpecimen, Services.AppSettings.Current.DefaultSpecimenDatingDays,
                Services.AppSettings.Current.DatingTransfusionLookbackDays) is string note
                ? times + " REVIEW: " + note
                : times;
            var eluates = _db.GetEluatesFor(sid);
            var receipt = Services.ReceiptChecklist.Evaluate(_db, _selectedSpecimen);
            ReceiptText = Services.ReceiptChecklist.Summary(receipt);
            ReceiptDetail = Services.ReceiptChecklist.Detail(receipt);
            ReceiptIncomplete = !Services.ReceiptChecklist.RequiredComplete(receipt);
            EluateLinkText = _selectedSpecimen.SourceAccession is string src
                ? Strings.Format(nameof(Strings.Specimens_Msg_Eluate), src)
                : eluates.Count > 0 ? "Eluates: " + string.Join(", ", eluates.Select(e => e.AccessionNumber)) : "None";
            foreach (var e in Services.InvestigationTimeline.Build(_db, _selectedSpecimen)) Timeline.Add(e);
            if (string.IsNullOrWhiteSpace(_selectedSpecimen.Mrn))
                PatientHistoryText = Strings.Specimens_Msg_NoMRNRecordedHistoryOtherSpecimens;
            else
            {
                var lines = Services.PatientHistory.Describe(
                    Services.PatientHistory.OtherSpecimens(_db, _selectedSpecimen));
                PatientHistoryText = lines.Count == 0
                    ? Strings.Format(nameof(Strings.Specimens_Msg_NoOtherSpecimensMRN), _selectedSpecimen.Mrn)
                    : string.Join(System.Environment.NewLine, lines);
            }
            LoadPatientWorkflows(_selectedSpecimen);
            return failed;
        }

        /// <summary>
        /// Suspected and ruled-out rows and pattern evidence from the current analysis (not an older saved
        /// list). Falls back to the saved lists and returns true when the analysis cannot be read.
        /// </summary>
        private bool LoadAnalysisSummary(string specimenId)
        {
            var failed = false;
            try
            {
                var result = AnalyzerCalls.Analyze(_main.Analyzer, specimenId, updateDb: false);
                PatternEvidence = SpecimenPatternEvidence.Format(result);
                foreach (var row in SpecimenPatternEvidence.SuspectedRows(result))
                    Antibodies.Add(row);
                foreach (var row in SpecimenPatternEvidence.RuleoutRows(result))
                    Ruleouts.Add(row);
            }
            catch (System.Exception ex)
            {
                failed = true;
                PatternEvidence = string.Empty;
                foreach (var a in _db.GetSpecimenAntibodies(specimenId)) Antibodies.Add(a);
                foreach (var r in _db.GetSpecimenRuleouts(specimenId)) Ruleouts.Add(r);
                _main.SetStatus(Strings.Format(nameof(Strings.Specimens_Msg_PatternEvidenceCouldNotRead), specimenId, ex.Message));
            }
            RuleoutNote = Ruleouts.Count == 0
                ? Strings.Specimens_Msg_NoSpecificityMeetsCurrentRuleOut
                : "";
            return failed;
        }

        /// <summary>
        /// After any specimen CRUD, refresh both this tab and any other tabs that hold a specimen list.
        /// </summary>
        private void NotifySpecimensChanged()
        {
            Refresh();
            _main.ReactionsVM.RefreshSpecimens();
            _main.AnalysisVM.Refresh();
            _main.ReportsVM.Refresh();
            _main.WorklistVM.Refresh();
        }

        private void AddSpecimen()
        {
            var dlg = new Views.Dialogs.SpecimenDialog();
            if (dlg.ShowDialog() != true) return;
            var existing = _db.GetSpecimen(dlg.AccessionNumber);
            if (existing != null)
            {
                var open = MessageBox.Show(
                    Strings.Format(nameof(Strings.Specimens_Msg_AccessionAlreadyExistsOpenSpecimenInstead), dlg.AccessionNumber),
                    Strings.Specimens_Msg_DuplicateAccession, MessageBoxButton.YesNo, MessageBoxImage.Information);
                if (open == MessageBoxResult.Yes)
                    SelectSpecimen(dlg.AccessionNumber);
                return;
            }
            var savedPast = new System.Collections.Generic.List<string>();
            if (!ConfirmEncounter(dlg.AccessionNumber, dlg.EncounterNumber, dlg.Mrn, savedPast)) return;
            if (!ConfirmPregnancy(dlg.Mrn, dlg.PregnancyStatusCode, savedPast)) return;
            try
            {
                Services.SpecimenSaveService.Save(_db, ToEdit(dlg, dlg.AccessionNumber, savedPast), isNew: true);
                _main.SetStatus(Strings.Format(nameof(Strings.Specimens_Msg_SpecimenAdded), dlg.AccessionNumber));
                NotifySpecimensChanged();
                SelectedSpecimen = Specimens.FirstOrDefault(s => s.AccessionNumber == dlg.AccessionNumber);
            }
            catch (System.Exception ex)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Specimens_Msg_SpecimenWasNotAddedNothingWas), ex.Message), Strings.Specimens_Msg_SpecimenNotSaved,
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>Warns, without blocking, when the encounter number is already on another patient's specimen.</summary>
        private bool ConfirmEncounter(string accession, string? encounter, string? mrn,
            System.Collections.Generic.List<string> savedPast)
        {
            string? warning;
            try { warning = Services.EncounterCheck.Describe(_db, accession, encounter, mrn); }
            catch (System.ArgumentException) { return true; } // the save reports the invalid value
            if (warning == null) return true;
            if (MessageBox.Show(warning + Strings.Specimens_Msg_SaveAnyway, Strings.Specimens_Msg_EncounterAnotherPatient,
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return false;
            savedPast.Add(warning);
            return true;
        }

        /// <summary>Warns, without blocking, when a pregnancy is recorded for a patient recorded as male.</summary>
        private bool ConfirmPregnancy(string? mrn, string pregnancyStatus,
            System.Collections.Generic.List<string> savedPast)
        {
            if (mrn == null) return true;
            var patient = _db.GetPatient(mrn);
            if (Services.PatientSexCheck.PregnancyConflict(patient?.Sex, pregnancyStatus, mrn) is not string warning) return true;
            if (MessageBox.Show(warning + Strings.Specimens_Msg_SaveAnyway, Strings.Specimens_Msg_PregnancyPatientSex,
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return false;
            savedPast.Add(warning);
            return true;
        }

        private static Services.SpecimenEdit ToEdit(Views.Dialogs.SpecimenDialog dlg, string accession,
            System.Collections.Generic.IReadOnlyList<string>? savedPast = null, long? expectedRowVersion = null) => new()
        {
            AccessionNumber = accession,
            ExpectedRowVersion = expectedRowVersion,
            SavedPastWarnings = savedPast ?? System.Array.Empty<string>(),
            Type = dlg.SpecimenType,
            ExpirationDate = dlg.ExpirationDate,
            IsActive = dlg.ItemIsActive,
            Notes = dlg.Notes,
            Phenotype = dlg.Phenotype,
            Genotype = dlg.Genotype,
            PreviousAntibodies = dlg.PreviousAntibodies,
            DatResult = dlg.DatResult,
            DatIgg = dlg.DatIgg,
            DatC3 = dlg.DatC3,
            Hemolysis = dlg.Hemolysis,
            TransfusionStatus = dlg.TransfusionStatusCode,
            LastTransfusionDate = dlg.LastTransfusionDate,
            TransfusionProducts = dlg.TransfusionProductCodes,
            TransfusionUnits = dlg.TransfusionUnits,
            Mrn = dlg.Mrn,
            SourceAccession = dlg.SourceAccession,
            CollectedAt = dlg.CollectedAt,
            ReceivedAt = dlg.ReceivedAt,
            Collector = dlg.Collector,
            CollectionLocation = dlg.CollectionLocation,
            OrderingLocation = dlg.OrderingLocation,
            OrderingProvider = dlg.OrderingProvider,
            EncounterNumber = dlg.EncounterNumber,
            PregnancyStatus = dlg.PregnancyStatusCode,
            PregnancyEndDate = dlg.PregnancyEndDate,
            RhigDate = dlg.RhigDate,
        };

        private void EditSpecimen()
        {
            if (SelectedSpecimen == null) return;
            // Edit the record as it is now (#22): its row version is checked again when saving, so a
            // change made at another workstation while the dialog is open is refused, never overwritten.
            var current = _db.GetSpecimen(SelectedSpecimen.AccessionNumber) ?? SelectedSpecimen;
            var dlg = new Views.Dialogs.SpecimenDialog(current);
            if (dlg.ShowDialog() != true) return;
            var savedPast = new System.Collections.Generic.List<string>();
            if (!ConfirmEncounter(current.AccessionNumber, dlg.EncounterNumber, dlg.Mrn, savedPast)) return;
            if (!ConfirmPregnancy(dlg.Mrn, dlg.PregnancyStatusCode, savedPast)) return;
            try
            {
                Services.SpecimenSaveService.Save(_db,
                    ToEdit(dlg, current.AccessionNumber, savedPast, current.RowVersion), isNew: false);
                _main.SetStatus(Strings.Format(nameof(Strings.Specimens_Msg_SpecimenUpdated), current.AccessionNumber));
                NotifySpecimensChanged();
            }
            catch (Data.ConcurrencyConflictException ex)
            {
                MessageBox.Show(ex.Message, Strings.Specimens_Msg_ChangedAnotherWorkstation, MessageBoxButton.OK, MessageBoxImage.Warning);
                NotifySpecimensChanged();
            }
            catch (System.Exception ex)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Specimens_Msg_NoChangesWereSaved), ex.Message), Strings.Specimens_Msg_SpecimenNotSaved,
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void DeleteSpecimen()
        {
            if (SelectedSpecimen == null) return;
            var acc = SelectedSpecimen.AccessionNumber;
            if (MessageBox.Show(Strings.Format(nameof(Strings.Specimens_Msg_DeleteSpecimenWillAlsoDeleteAll), acc),
                Strings.Specimens_Msg_ConfirmDelete, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            try
            {
                _db.DeleteSpecimen(acc);
            }
            catch (System.InvalidOperationException ex)
            {
                MessageBox.Show(ex.Message, Strings.Specimens_Msg_SpecimenNotDeleted, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _main.SetStatus(Strings.Format(nameof(Strings.Specimens_Msg_SpecimenDeleted), acc));
            NotifySpecimensChanged();
        }

        private void OpenReactions()
        {
            if (SelectedSpecimen == null) return;
            _main.OpenSpecimenReactions(SelectedSpecimen.AccessionNumber);
        }

        private void OpenAnalysis()
        {
            if (SelectedSpecimen == null) return;
            _main.OpenSpecimenAnalysis(SelectedSpecimen.AccessionNumber);
        }

        private void OpenReport()
        {
            if (SelectedSpecimen == null) return;
            _main.OpenSpecimenReport(SelectedSpecimen.AccessionNumber);
        }

        private void AttachPanel()
        {
            if (SelectedSpecimen == null) return;
            var allPanels = _db.GetAllPanels();
            var linked = _db.GetSpecimenPanels(SelectedSpecimen.AccessionNumber)
                .Select(p => p.PanelId).ToHashSet();
            var available = allPanels.Where(p => !linked.Contains(p.PanelId) && p.IsActive).ToList();

            var dlg = new Views.Dialogs.SelectPanelDialog(available);
            if (dlg.ShowDialog() != true || dlg.SelectedPanel == null) return;
            _db.LinkSpecimenPanel(SelectedSpecimen.AccessionNumber, dlg.SelectedPanel.PanelId);
            _main.SetStatus(Strings.Format(nameof(Strings.Specimens_Msg_PanelAttached), dlg.SelectedPanel.Name));
            LoadSpecimenDetails();
            _main.ReactionsVM.RefreshSpecimens();
        }

        private void DetachPanel()
        {
            if (SelectedSpecimen == null || SelectedLinkedPanel == null) return;
            if (MessageBox.Show(Strings.Format(nameof(Strings.Specimens_Msg_DetachPanel), SelectedLinkedPanel.Name),
                Strings.Specimens_Msg_Confirm, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            try
            {
                _db.UnlinkSpecimenPanel(SelectedSpecimen.AccessionNumber, SelectedLinkedPanel.PanelId);
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(ex.Message, Strings.Specimens_Msg_PanelNotDetached, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _main.SetStatus(Strings.Specimens_Msg_PanelDetached);
            LoadSpecimenDetails();
            _main.ReactionsVM.RefreshSpecimens();
        }
    }
}

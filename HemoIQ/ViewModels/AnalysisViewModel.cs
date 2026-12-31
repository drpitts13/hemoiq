using HemoIQ.Resources;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    /// <summary>
    /// The Analysis tab: picks the specimen, runs or reloads its analysis, and fills the result tabs.
    /// The rows come from <see cref="AnalysisRowMapper"/> and the summary from
    /// <see cref="AnalysisSummaryBuilder"/>; the Suggestions pane (<see cref="Suggestions"/>) and the
    /// final identification (<see cref="FinalId"/>) are child view models.
    /// </summary>
    public class AnalysisViewModel : BaseViewModel
    {
        private readonly DatabaseService _db;
        private readonly AntibodyAnalyzer _analyzer;
        private readonly MainViewModel _main;

        public ObservableCollection<Specimen> Specimens { get; } = new();
        public ObservableCollection<SuspectedRow> SuspectedRows { get; } = new();
        public ObservableCollection<RuleoutRow> RuleoutRows { get; } = new();
        public ObservableCollection<PatternRow> PatternRows { get; } = new();
        public ObservableCollection<CombinationRow> CombinationRows { get; } = new();
        public ObservableCollection<GatedRuleoutRow> GatedRuleoutRows { get; } = new();
        public ObservableCollection<TreatmentInferenceRow> TreatmentInferenceRows { get; } = new();
        /// <summary>Cells of a treated run matched with an untreated run on another panel by antigen profile.</summary>
        public ObservableCollection<CrossPanelPairRow> CrossPanelPairRows { get; } = new();
        public ObservableCollection<AbsorptionConclusionRow> AbsorptionConclusionRows { get; } = new();
        public ObservableCollection<EvidenceCellRow> SupportingCells { get; } = new();
        public ObservableCollection<EvidenceCellRow> ConflictingCells { get; } = new();
        public ObservableCollection<RuleoutDetailRow> RuleoutDetailRows { get; } = new();
        public ObservableCollection<DosageRow> DosageRows { get; } = new();
        public ObservableCollection<SelectedCellRow> SelectedCellRows { get; } = new();
        public ObservableCollection<PatientTypingRow> PatientTypingRows { get; } = new();
        public ObservableCollection<CandidateExplanationRow> ExplanationRows { get; } = new();
        /// <summary>In-stock selected-cell inventory vials the selected-cell logic would suggest (Selected Cells tab).</summary>
        public ObservableCollection<InventoryMatchRow> InventoryMatchRows { get; } = new();

        /// <summary>The Heat map tab: cells × antigens of the shown analysis.</summary>
        public ExclusionMatrixViewModel HeatMap { get; } = new();

        /// <summary>The Suggestions pane above the result tabs.</summary>
        public SuggestionsPaneViewModel Suggestions { get; } = new();
        /// <summary>The Final identification row: suggested or confirmed call, Confirm ID and Clear.</summary>
        public FinalIdentificationViewModel FinalId { get; }
        /// <summary>The identification rule row: the rule in force and the per-analysis override (round 3 #31).</summary>
        public RuleOverrideViewModel RuleOverride { get; }

        private AnalysisResult? _lastResult;

        /// <summary>The analysis on screen, or null (the Reactions tab's why tooltips reuse it).</summary>
        public AnalysisResult? LastResult => _lastResult;
        private List<Specimen> _allSpecimens = new();

        private string _specimenFilter = string.Empty;
        public string SpecimenFilter
        {
            get => _specimenFilter;
            set { if (SetField(ref _specimenFilter, value)) ApplySpecimenFilter(); }
        }

        private Specimen? _selectedSpecimen;
        public Specimen? SelectedSpecimen
        {
            get => _selectedSpecimen;
            set
            {
                var previous = _selectedSpecimen?.AccessionNumber;
                if (!SetField(ref _selectedSpecimen, value)) return;
                var loaded = AutoLoadAnalysis();
                if (loaded
                    && _main.SelectedTabIndex == 4
                    && !string.Equals(previous, _selectedSpecimen?.AccessionNumber, StringComparison.Ordinal))
                    AnnounceStatus();
            }
        }

        private string _summaryText = string.Empty;
        public string SummaryText
        {
            get => _summaryText;
            set => SetField(ref _summaryText, value);
        }

        private bool _isStale;
        public bool IsStale
        {
            get => _isStale;
            set => SetField(ref _isStale, value);
        }

        private string _staleMessage = string.Empty;
        /// <summary>Banner text: why the shown analysis is out of date.</summary>
        public string StaleMessage
        {
            get => _staleMessage;
            private set => SetField(ref _staleMessage, value);
        }

        /// <summary>Recomputes the stale banner for the selected specimen (also called after Preferences change).</summary>
        public void RefreshStaleState()
        {
            var reason = SelectedSpecimen == null ? null : _db.AnalysisStaleText(SelectedSpecimen.AccessionNumber);
            IsStale = reason != null;
            StaleMessage = reason == null ? string.Empty : Strings.Format(nameof(Strings.Analysis_Msg_AnalysisStaleRunAnalysisAgain), reason);
        }

        public ICommand AnalyzeCommand { get; }
        public ICommand RefreshSpecimensCommand { get; }
        public ICommand AddSelectedToFinalIdCommand { get; }
        public ICommand OpenReactionsCommand { get; }
        public ICommand OpenReportCommand { get; }

        private SuspectedRow? _selectedSuspected;
        public SuspectedRow? SelectedSuspected
        {
            get => _selectedSuspected;
            set
            {
                if (SetField(ref _selectedSuspected, value))
                {
                    LoadSuspectedEvidence();
                    if (AddSelectedToFinalIdCommand is RelayCommand addCmd)
                        addCmd.RaiseCanExecuteChanged();
                }
            }
        }

        private RuleoutRow? _selectedRuleout;
        public RuleoutRow? SelectedRuleout
        {
            get => _selectedRuleout;
            set
            {
                if (SetField(ref _selectedRuleout, value))
                    LoadRuleoutDetails();
            }
        }

        private CandidateExplanationRow? _selectedExplanation;
        public CandidateExplanationRow? SelectedExplanation
        {
            get => _selectedExplanation;
            set
            {
                if (SetField(ref _selectedExplanation, value))
                    OnPropertyChanged(nameof(ExplainNarrative));
            }
        }

        public string ExplainNarrative =>
            SelectedExplanation?.Narrative
            ?? Strings.Analysis_Msg_SelectCandidateReviewRuleOutSupporting;

        private string _treatmentComparisonText = "";
        public string TreatmentComparisonText
        {
            get => _treatmentComparisonText;
            private set => SetField(ref _treatmentComparisonText, value);
        }

        private string _crossPanelText = "";
        /// <summary>Cross-panel comparison summaries and per-antigen treatment effects, one per line.</summary>
        public string CrossPanelText
        {
            get => _crossPanelText;
            private set => SetField(ref _crossPanelText, value);
        }

        private string _adsorptionScoreExclusionText = "";
        public string AdsorptionScoreExclusionText
        {
            get => _adsorptionScoreExclusionText;
            private set => SetField(ref _adsorptionScoreExclusionText, value);
        }

        /// <param name="session">The session; the database's session when null.</param>
        public AnalysisViewModel(DatabaseService db, AntibodyAnalyzer analyzer, MainViewModel main, ISessionContext? session = null)
        {
            _db = db;
            _analyzer = analyzer;
            _main = main;
            FinalId = new FinalIdentificationViewModel(db, analyzer, main,
                () => SelectedSpecimen, () => SuspectedRows, () => _lastResult?.Acs, session);
            RuleOverride = new RuleOverrideViewModel(db, () => SelectedSpecimen, session ?? db.Session, RefreshStaleState);
            // Confirm ID and Clear on this screen lock and unlock the rule override (round 3 gap b).
            FinalId.FinalCallChanged += RuleOverride.RefreshLockState;

            AnalyzeCommand = new AsyncRelayCommand(RunAnalysisAsync, () => SelectedSpecimen != null && IsNotBusy);
            RefreshSpecimensCommand = new RelayCommand(Refresh, () => IsNotBusy);
            AddSelectedToFinalIdCommand = new RelayCommand(AddSelectedToFinalId,
                () => SelectedSpecimen != null && SelectedSuspected != null);
            OpenReactionsCommand = new RelayCommand(OpenReactions, () => SelectedSpecimen != null);
            OpenReportCommand = new RelayCommand(OpenReport, () => SelectedSpecimen != null);
            Refresh();
        }

        public void SelectSpecimen(string accessionNumber)
        {
            if (_allSpecimens.Count == 0)
                _allSpecimens = _db.GetAllSpecimens();
            var match = _allSpecimens.FirstOrDefault(s => s.AccessionNumber == accessionNumber);
            if (match != null && !match.MatchesFilter(_specimenFilter))
            {
                _specimenFilter = string.Empty;
                OnPropertyChanged(nameof(SpecimenFilter));
            }
            ApplySpecimenFilter(accessionNumber);
        }

        public void Refresh()
        {
            var sid = SelectedSpecimen?.AccessionNumber;
            _allSpecimens = _db.GetAllSpecimens();
            ApplySpecimenFilter(sid);
        }

        private void ApplySpecimenFilter(string? preferredAccession = null)
        {
            preferredAccession ??= SelectedSpecimen?.AccessionNumber;
            Specimens.Clear();
            foreach (var s in _allSpecimens.Where(x => x.MatchesFilter(_specimenFilter)))
                Specimens.Add(s);
            SelectedSpecimen = preferredAccession != null
                ? Specimens.FirstOrDefault(s => s.AccessionNumber == preferredAccession)
                    ?? Specimens.FirstOrDefault()
                : Specimens.FirstOrDefault();
        }

        public void OnTabSelected()
        {
            RefreshStaleState();
        }

        public void AnnounceStatus() =>
            _main.SetStatus(ScreenStatus.Analysis(
                SelectedSpecimen?.AccessionNumber,
                SelectedSpecimen?.LastAnalyzedAt != null,
                IsStale,
                SuspectedRows.Count,
                RuleoutRows.Count));

        /// <summary>
        /// Called automatically when the selected specimen changes.
        /// If the specimen has been analyzed before, reloads those results without
        /// updating the database (preserving the stale-analysis indicator).
        /// </summary>
        private bool AutoLoadAnalysis()
        {
            ClearResults();
            if (SelectedSpecimen == null)
            {
                FinalId.Load(null);
                RuleOverride.Load(null);
                return true;
            }

            RefreshStaleState();
            FinalId.Load(SelectedSpecimen);
            RuleOverride.Load(SelectedSpecimen);

            // Only auto-populate if a previous analysis run exists
            if (SelectedSpecimen.LastAnalyzedAt == null) return true;

            try
            {
                var result = AnalyzerCalls.Analyze(_analyzer, SelectedSpecimen.AccessionNumber, updateDb: false);
                PopulateFromResult(result);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Triggered by the Run Analysis button: computes and persists on a background thread, with the
        /// screen and status bar showing the work, then fills the results on the UI thread.
        /// </summary>
        public async Task RunAnalysisAsync()
        {
            if (SelectedSpecimen == null || IsBusy) return;
            var reactions = _main.ReactionsVM;
            if (UnsavedWorkGuard.AnalysisWouldIgnoreUnsavedGrades(SelectedSpecimen.AccessionNumber, reactions.UnsavedAccession))
            {
                var answer = MessageBox.Show(UnsavedWorkGuard.AnalysisPrompt(reactions.UnsavedGradesDescription!),
                    Strings.Analysis_Msg_UnsavedReactionGrades, MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
                if (answer == MessageBoxResult.Cancel) return;
                if (answer == MessageBoxResult.Yes && !reactions.SaveUnsavedGrades())
                {
                    _main.SetStatus(Strings.Analysis_Msg_AnalysisNotRunReactionGradesWere);
                    return;
                }
            }
            _main.SetStatus(Strings.Analysis_Msg_RunningAnalysis);
            var accession = SelectedSpecimen.AccessionNumber;

            try
            {
                var result = await RunBusyAsync(Strings.Analysis_Msg_RunningAnalysis,
                    () => AnalyzerCalls.Analyze(_analyzer, accession, updateDb: true), _main);
                if (SelectedSpecimen?.AccessionNumber != accession)
                {
                    // The user moved to another specimen while it ran: keep that one on screen.
                    _main.SetStatus(Strings.Format(nameof(Strings.Analysis_Msg_AnalysisComplete), accession));
                    _main.SpecimensVM.Refresh();
                    await _main.WorklistVM.RefreshAsync();
                    return;
                }
                PopulateFromResult(result);
                FinalId.OfferAcsException(result);
                RefreshStaleState();
                _main.SetStatus(Strings.Format(nameof(Strings.Analysis_Msg_AnalysisCompleteSuspectedRuledOut), SuspectedRows.Count, RuleoutRows.Count));
                _main.SpecimensVM.Refresh();
                await _main.WorklistVM.RefreshAsync();
            }
            catch (RecordLockedException ex)
            {
                MessageBox.Show(ex.Message, Strings.Analysis_Msg_RecordLocked,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ClearResults()
        {
            SuspectedRows.Clear();
            RuleoutRows.Clear();
            PatternRows.Clear();
            CombinationRows.Clear();
            GatedRuleoutRows.Clear();
            TreatmentInferenceRows.Clear();
            AbsorptionConclusionRows.Clear();
            AdsorptionScoreExclusionText = "";
            TreatmentComparisonText = "";
            CrossPanelPairRows.Clear();
            CrossPanelText = "";
            SupportingCells.Clear();
            ConflictingCells.Clear();
            RuleoutDetailRows.Clear();
            DosageRows.Clear();
            SelectedCellRows.Clear();
            PatientTypingRows.Clear();
            ExplanationRows.Clear();
            Suggestions.Clear();
            HeatMap.Clear();
            InventoryMatchRows.Clear();
            SummaryText = string.Empty;
            RuleOverride?.ShowResult(null);
            _lastResult = null;
            _selectedSuspected = null;
            _selectedRuleout = null;
            _selectedExplanation = null;
            OnPropertyChanged(nameof(SelectedSuspected));
            OnPropertyChanged(nameof(SelectedRuleout));
            OnPropertyChanged(nameof(SelectedExplanation));
            OnPropertyChanged(nameof(ExplainNarrative));
        }

        private void PopulateFromResult(AnalysisResult result)
        {
            ClearResults();
            _lastResult = result;

            Fill(SuspectedRows, AnalysisRowMapper.SuspectedRows(result));
            Fill(RuleoutRows, AnalysisRowMapper.RuleoutRows(result, (result.SettingsUsed ?? AppSettings.Current).AcsRuleoutCount));
            Fill(PatternRows, AnalysisRowMapper.PatternRows(result));
            Fill(CombinationRows, AnalysisRowMapper.CombinationRows(result));
            Fill(GatedRuleoutRows, AnalysisRowMapper.GatedRuleoutRows(result));
            Fill(TreatmentInferenceRows, AnalysisRowMapper.TreatmentInferenceRows(result));
            TreatmentComparisonText = AnalysisRowMapper.TreatmentComparisonText(result);
            Fill(CrossPanelPairRows, AnalysisRowMapper.CrossPanelPairRows(result));
            CrossPanelText = AnalysisRowMapper.CrossPanelText(result);
            AdsorptionScoreExclusionText = AnalysisRowMapper.AdsorptionScoreExclusionText(result);
            Fill(AbsorptionConclusionRows, AnalysisRowMapper.AbsorptionConclusionRows(result));
            Fill(DosageRows, AnalysisRowMapper.DosageRows(result));
            Fill(SelectedCellRows, AnalysisRowMapper.SelectedCellRows(result));
            Fill(PatientTypingRows, AnalysisRowMapper.PatientTypingRows(result));
            Fill(ExplanationRows, AnalysisRowMapper.ExplanationRows(result));
            SelectedExplanation = ExplanationRows.FirstOrDefault();

            Suggestions.Show(result.Suggestions);

            SelectedSuspected = SuspectedRows.FirstOrDefault();
            SelectedRuleout = RuleoutRows.FirstOrDefault();

            SummaryText = AnalysisSummaryBuilder.Build(result);
            RuleOverride.ShowResult(result);
            FinalId.Load(SelectedSpecimen);
            ShowHeatMapAndInventory(result);
        }

        /// <summary>
        /// Fills the Heat map from the result plus the typing and grades of the runs it used (read, not re-analyzed),
        /// and the in-stock inventory cells. A read failure leaves them empty; the rest of the analysis still shows.
        /// </summary>
        private void ShowHeatMapAndInventory(AnalysisResult result)
        {
            try
            {
                var inputs = new List<MatrixRunInput>();
                var cellsByPanel = new Dictionary<int, List<PanelCell>>();
                foreach (var run in _db.GetAllSpecimenRuns(result.SpecimenId))
                {
                    if (!cellsByPanel.TryGetValue(run.PanelId, out var cells))
                        cellsByPanel[run.PanelId] = cells = _db.GetPanelCells(run.PanelId);
                    var reactions = new Dictionary<string, Reaction>(StringComparer.OrdinalIgnoreCase);
                    foreach (var r in _db.GetReactions(run.RunId)) reactions[r.CellNumber] = r;
                    inputs.Add(new MatrixRunInput(run, run.PanelName, cells, reactions));
                }
                HeatMap.Show(ExclusionMatrix.Build(result, inputs, AntigenConstants.AllKnownAntigens), result);
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException)
            {
                HeatMap.Clear();
            }
            try
            {
                foreach (var m in SelectedCellInventory.InStockFor(result, _db.GetSelectedCells(activeOnly: true)))
                    InventoryMatchRows.Add(new InventoryMatchRow(m));
            }
            catch (System.Data.Common.DbException)
            {
                // Inventory unavailable: the panel-cell suggestions still show.
            }
        }

        private static void Fill<T>(ObservableCollection<T> target, IEnumerable<T> rows)
        {
            foreach (var row in rows)
                target.Add(row);
        }

        private void AddSelectedToFinalId()
        {
            if (SelectedSuspected == null) return;
            FinalId.FinalAntibodiesText = FinalIdentificationViewModel.AppendAntibodyToFinalId(
                FinalId.FinalAntibodiesText, SelectedSuspected.Antibody);
            _main.SetStatus(Strings.Format(nameof(Strings.Analysis_Msg_AddedFinalID), SelectedSuspected.Antibody));
        }

        private void OpenReactions()
        {
            if (SelectedSpecimen == null) return;
            _main.OpenSpecimenReactions(SelectedSpecimen.AccessionNumber);
        }

        private void OpenReport()
        {
            if (SelectedSpecimen == null) return;
            _main.OpenSpecimenReport(SelectedSpecimen.AccessionNumber);
        }

        private void LoadSuspectedEvidence()
        {
            SupportingCells.Clear();
            ConflictingCells.Clear();
            if (_lastResult == null || SelectedSuspected == null) return;
            var (supporting, conflicting) = AnalysisRowMapper.EvidenceRowsFor(_lastResult, SelectedSuspected.Antibody);
            Fill(SupportingCells, supporting);
            Fill(ConflictingCells, conflicting);
        }

        private void LoadRuleoutDetails()
        {
            RuleoutDetailRows.Clear();
            if (_lastResult == null || SelectedRuleout == null) return;
            Fill(RuleoutDetailRows, AnalysisRowMapper.DetailRowsFor(_lastResult, SelectedRuleout.Antibody));
        }
    }
}

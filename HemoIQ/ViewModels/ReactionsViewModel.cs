using HemoIQ.Resources;
using System;
using System.Collections.Generic;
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
    /// The Reactions tab: picks the specimen, panel and run, and holds the grade grid. The filter row
    /// (<see cref="Filter"/>), run comparison (<see cref="Compare"/>), saving (<see cref="ReactionSaveFlow"/>),
    /// run and deletion commands (<see cref="PanelRunActions"/>) and draft recovery
    /// (<see cref="ReactionDraftRecovery"/>) live in their own classes.
    /// </summary>
    public class ReactionsViewModel : BaseViewModel
    {
        private readonly DatabaseService _db;
        private readonly MainViewModel _main;
        private readonly ReactionSaveFlow _save;
        private readonly PanelRunActions _runActions;
        private readonly ReactionDraftRecovery _recovery;

        public ObservableCollection<Specimen> Specimens { get; } = new();
        public ObservableCollection<Panel> Panels { get; } = new();
        public ObservableCollection<PanelRun> Runs { get; } = new();
        public ObservableCollection<ReactionRow> Rows { get; } = new();

        /// <summary>The filter row above the grid; <see cref="AntigramFilterViewModel.VisibleRows"/> feeds the grid.</summary>
        public AntigramFilterViewModel Filter { get; }
        /// <summary>The compare grid below the grades.</summary>
        public RunCompareViewModel Compare { get; }

        private bool _gradesDirty;
        public bool HasUnsavedGrades => _gradesDirty;
        /// <summary>Recovery file for unsaved grades; written on each edit, removed on save or discard.
        /// Tests point it at a temporary folder so they never touch the workstation's own draft.</summary>
        public ReactionDraftStore Drafts { get; set; } = new();
        /// <summary>Undo and redo of unsaved grid edits since the last load or save.</summary>
        public GridEditHistory History { get; } = new();
        private bool _applyingHistory;

        /// <summary>The lab's grade scale (grades offered, synonyms accepted), read from the current settings.</summary>
        public static GradeScale CurrentScale => GradeScale.FromSettings(AppSettings.Current);
        /// <summary>The lab's names for the built-in phases and treatments.</summary>
        public static MethodNames CurrentMethodNames => Services.MethodNames.FromSettings(AppSettings.Current);
        /// <summary>Accession whose grades are entered but not saved, or null.</summary>
        public string? UnsavedAccession => _gradesDirty ? SelectedSpecimen?.AccessionNumber : null;
        /// <summary>"2026-002 (Panel A, Untreated)" while grades are unsaved, or null.</summary>
        public string? UnsavedGradesDescription => _gradesDirty && SelectedSpecimen != null
            ? UnsavedGradesDescriptionFor(SelectedSpecimen.AccessionNumber)
            : null;

        public void NotePaste(int count, string phase, string firstCell, string lastCell) =>
            _main.SetStatus(ReactionMessages.Pasted(count, phase, firstCell, lastCell));

        /// <summary>Saves the unsaved grades with the usual checks (expired lot, reason). False if not saved.</summary>
        public bool SaveUnsavedGrades() => !_gradesDirty || _save.SaveUnsavedGrades();

        private Specimen? _selectedSpecimen;
        public Specimen? SelectedSpecimen
        {
            get => _selectedSpecimen;
            set
            {
                if (_selectedSpecimen?.AccessionNumber == value?.AccessionNumber)
                {
                    _selectedSpecimen = value;
                    return;
                }
                if (!ConfirmDiscardUnsaved())
                {
                    OnPropertyChanged();
                    return;
                }
                if (SetField(ref _selectedSpecimen, value))
                {
                    RefreshPanels();
                    RefreshRuledOutAntigens();
                }
            }
        }

        private Panel? _selectedPanel;
        public Panel? SelectedPanel
        {
            get => _selectedPanel;
            set
            {
                if (_selectedPanel?.PanelId == value?.PanelId)
                {
                    _selectedPanel = value;
                    return;
                }
                if (!ConfirmDiscardUnsaved())
                {
                    OnPropertyChanged();
                    return;
                }
                if (SetField(ref _selectedPanel, value))
                {
                    RefreshExtraAntigens();
                    RefreshRuns();
                }
            }
        }

        private PanelRun? _selectedRun;
        public PanelRun? SelectedRun
        {
            get => _selectedRun;
            set
            {
                if (_selectedRun?.RunId == value?.RunId)
                {
                    _selectedRun = value;
                    return;
                }
                if (!ConfirmDiscardUnsaved())
                {
                    OnPropertyChanged();
                    return;
                }
                if (SetField(ref _selectedRun, value))
                {
                    UpdateTreatmentBanner();
                    Compare.RefreshChoices();
                    LoadReactions();
                }
            }
        }

        private bool _keyboardGrading;

        /// <summary>
        /// Keyboard grading mode (round 2 #40): typed grade tokens (0, w, 1+ … 4+, NT, H …) grade the current
        /// phase cell and move to the next cell; Backspace goes back. Each grade is one undo step.
        /// </summary>
        public bool KeyboardGrading
        {
            get => _keyboardGrading;
            set
            {
                if (_keyboardGrading == value) return;
                _keyboardGrading = value;
                OnPropertyChanged();
                _main?.SetStatus(value ? KeyboardGradingOnStatus : Strings.Reactions_Msg_KeyboardGradingOff);
            }
        }

        /// <summary>Keyboard grading: a character no grade on the scale starts with.</summary>
        public void NoteKeyboardGradeRejected(char typed, GradeScale scale) =>
            _main?.SetStatus(Strings.Format(nameof(Strings.Reactions_Msg_NotGradeLabSScale), typed, scale.Describe()));

        /// <summary>Keyboard grading: an unfinished spelling (a lab synonym that shares its first letters with another grade).</summary>
        public void NoteKeyboardGradePending(string pending) =>
            _main?.SetStatus(Strings.Format(nameof(Strings.Reactions_Msg_TypedKeepTypingPressEnterRecord), pending));

        public static string KeyboardGradingOnStatus =>
            Strings.Reactions_Msg_KeyboardGradingTypeGrade0W;

        public bool HideRuledOutAntigenColumns
        {
            get => AppSettings.Current.HideRuledOutAntigenColumns;
            set
            {
                if (AppSettings.Current.HideRuledOutAntigenColumns == value) return;
                AppSettings.Current.HideRuledOutAntigenColumns = value;
                SettingsService.Save();
                ApplyColumnVisibilitySettings();
            }
        }

        public bool ShowAntigramDosage
        {
            get => AppSettings.Current.ShowAntigramDosage;
            set
            {
                if (AppSettings.Current.ShowAntigramDosage == value) return;
                AppSettings.Current.ShowAntigramDosage = value;
                SettingsService.Save();
                RefreshExtraAntigens();
                OnPropertyChanged();
            }
        }

        private List<Specimen> _allSpecimens = new();
        private string _specimenFilter = string.Empty;
        public string SpecimenFilter
        {
            get => _specimenFilter;
            set { if (SetField(ref _specimenFilter, value)) ApplySpecimenFilter(); }
        }

        /// <summary>Antigen names ruled out for the current specimen (column header colouring).</summary>
        private HashSet<string> _ruledOutAntigens = new();
        public HashSet<string> RuledOutAntigens
        {
            get => _ruledOutAntigens;
            private set => SetField(ref _ruledOutAntigens, value);
        }

        /// <summary>Antigens destroyed by the currently selected run's cell treatment.</summary>
        private HashSet<string> _destroyedAntigens = new();
        public HashSet<string> DestroyedAntigens
        {
            get => _destroyedAntigens;
            private set => SetField(ref _destroyedAntigens, value);
        }

        /// <summary>Phases suppressed by the currently selected run's serum treatment.</summary>
        private HashSet<string> _nonInterpretablePhases = new();
        public HashSet<string> NonInterpretablePhases
        {
            get => _nonInterpretablePhases;
            private set => SetField(ref _nonInterpretablePhases, value);
        }

        private string _treatmentBannerText = string.Empty;
        public string TreatmentBannerText
        {
            get => _treatmentBannerText;
            private set
            {
                if (SetField(ref _treatmentBannerText, value))
                    OnPropertyChanged(nameof(TreatmentBannerVisibility));
            }
        }

        public Visibility TreatmentBannerVisibility =>
            string.IsNullOrEmpty(_treatmentBannerText) ? Visibility.Collapsed : Visibility.Visible;

        private IReadOnlyList<string> _extraAntigens = Array.Empty<string>();
        public IReadOnlyList<string> ExtraAntigens
        {
            get => _extraAntigens;
            private set => SetField(ref _extraAntigens, value);
        }

        private IReadOnlyList<string> _antigenDisplayOrder = Array.Empty<string>();
        public IReadOnlyList<string> AntigenDisplayOrder
        {
            get => _antigenDisplayOrder;
            private set
            {
                if (SetField(ref _antigenDisplayOrder, value))
                    Filter.SetAntigenOrder(_antigenDisplayOrder);
            }
        }

        private string _saveStatusMessage = string.Empty;
        public string SaveStatusMessage
        {
            get => _saveStatusMessage;
            private set
            {
                if (SetField(ref _saveStatusMessage, value))
                    OnPropertyChanged(nameof(SaveStatusVisibility));
            }
        }

        public Visibility SaveStatusVisibility =>
            string.IsNullOrEmpty(_saveStatusMessage) ? Visibility.Collapsed : Visibility.Visible;

        private bool _saveStatusIsSuccess;
        public bool SaveStatusIsSuccess
        {
            get => _saveStatusIsSuccess;
            private set => SetField(ref _saveStatusIsSuccess, value);
        }

        public string EntryProgressText
        {
            get
            {
                if (Rows.Count == 0) return string.Empty;
                return (GradesReadOnly ? ViewOnlyNote : "") + FormatEntryProgress(Rows.Count(r => r.HasEnteredGrade), Rows.Count);
            }
        }

        public const string ViewOnlyNote = "View only: grades are shown but cannot be changed in this session. ";

        /// <summary>
        /// True when the signed-in session may not record results (Read-only role or unregistered login):
        /// the grid is read-only, grade keys and paste do nothing, and no recovery draft is written.
        /// </summary>
        public bool GradesReadOnly => !_session.CanRecord;

        /// <summary>Called when the signed-in user or role may have changed.</summary>
        public void NotifySessionChanged()
        {
            OnPropertyChanged(nameof(GradesReadOnly));
            RefreshEntryProgress();
        }

        public static string FormatEntryProgress(int entered, int total)
        {
            if (total <= 0) return string.Empty;
            if (entered >= total) return Strings.Format(nameof(Strings.Reactions_Msg_AllCellsHaveGrades), total);
            return Strings.Format(nameof(Strings.Reactions_Msg_GradesEnteredCells), entered, total);
        }

        private void RefreshEntryProgress() => OnPropertyChanged(nameof(EntryProgressText));

        private void OnRowEdit(ReactionRow row, GradeEdit edit)
        {
            if (!_applyingHistory && !GradesReadOnly) History.Record(edit);
        }

        /// <summary>Groups the grid edits made until the scope is disposed (a paste, Fill 0s, a clear) into one undo step.</summary>
        public IDisposable BeginEditBatch() => History.BeginBatch();

        public void Undo() => ApplyHistory(History.Undo(), "Undid");

        public void Redo() => ApplyHistory(History.Redo(), "Redid");

        private void ApplyHistory(IReadOnlyList<GradeEdit> edits, string verb)
        {
            if (edits.Count == 0 || GradesReadOnly) return;
            _applyingHistory = true;
            try
            {
                foreach (var e in edits)
                    Rows.FirstOrDefault(r => string.Equals(r.CellNumber, e.CellNumber, StringComparison.Ordinal))
                        ?.SetGrade(e.Phase, e.After);
            }
            finally { _applyingHistory = false; }
            Compare.Rebuild();
            Filter.Apply();
            RefreshEntryProgress();
            if (History.IsAtSavePoint)
            {
                // Back to what is stored: nothing left to save or recover.
                MarkGradesClean(resetHistory: false);
                Drafts.Delete();
            }
            _main.SetStatus(ReactionMessages.UndoRedo(verb, edits));
        }

        /// <summary>Sets every grade on one row to NT (unsaved, one undo step).</summary>
        public void ClearRowGrades(ReactionRow row)
        {
            if (GradesReadOnly) return;
            using (BeginEditBatch())
                if (!row.ClearGrades()) return;
            _main.SetStatus(Strings.Format(nameof(Strings.Reactions_Msg_ClearedGradesCellNotSavedCtrl), row.CellNumber));
        }

        /// <summary>Sets every grade on the grid to NT (unsaved, one undo step). Stored grades stay until Save.</summary>
        public void ClearAllGrades()
        {
            if (GradesReadOnly || Rows.Count == 0) return;
            int changed = 0;
            using (BeginEditBatch())
                foreach (var row in Rows)
                    if (row.ClearGrades()) changed++;
            Compare.Rebuild();
            Filter.Apply();
            RefreshEntryProgress();
            _main.SetStatus(changed == 0
                ? Strings.Reactions_Msg_NoGradesClear
                : Strings.Format(nameof(Strings.Reactions_Msg_ClearedGradesCellSGridNot), changed));
        }

        private void OnGradeEdited()
        {
            RefreshEntryProgress();
            Filter.OnGradeEdited();
            if (!_restoringDraft) WriteDraft();
            if (_gradesDirty) return;
            _gradesDirty = true;
            OnPropertyChanged(nameof(HasUnsavedGrades));
        }

        private bool _restoringDraft;

        private void WriteDraft()
        {
            if (SelectedSpecimen == null || SelectedRun == null || GradesReadOnly) return;
            Drafts.Save(new ReactionDraft
            {
                SpecimenId = SelectedSpecimen.AccessionNumber,
                RunId = SelectedRun.RunId,
                PanelId = SelectedRun.PanelId,
                RunDescription = UnsavedGradesDescriptionFor(SelectedSpecimen.AccessionNumber),
                SavedAtUtc = DateTime.UtcNow.ToString("o"),
                Operator = AnalysisRuleTrace.ResolveOperator(AppSettings.Current),
                Rows = Rows.Select(r => new ReactionDraftRow
                {
                    Cell = r.CellNumber, IS = r.IS, C37 = r.C37, AHG = r.AHG, CC = r.CC,
                    Extra = r.ExtraPhaseValues.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase),
                }).ToList(),
            });
        }

        private string UnsavedGradesDescriptionFor(string accession) =>
            ReactionMessages.UnsavedGradesDescription(accession, SelectedRun?.PanelName ?? SelectedPanel?.Name, SelectedRun?.DisplayLabel);

        /// <summary>Puts recovered grades back on the grid, still unsaved, and rewrites the recovery file.</summary>
        internal void RestoreDraftRows(IEnumerable<ReactionDraftRow> changed)
        {
            _restoringDraft = true;
            try
            {
                using var batch = BeginEditBatch();
                foreach (var d in changed)
                {
                    var row = Rows.FirstOrDefault(r => string.Equals(r.CellNumber, d.Cell, StringComparison.OrdinalIgnoreCase));
                    if (row == null) continue;
                    row.IS = d.IS; row.C37 = d.C37; row.AHG = d.AHG; row.CC = d.CC;
                    foreach (var (phase, value) in d.Extra)
                        if (row.Extra.TryGetValue(phase, out var g)) g.Value = value;
                }
            }
            finally { _restoringDraft = false; }
            WriteDraft();
        }

        /// <summary>Removes the recovery file: the grades were saved or the user chose to discard them.</summary>
        public void DiscardDraft() => Drafts.Delete();

        /// <summary>
        /// Startup: a recovery file means the application did not close normally. Offers to put
        /// the recovered grades back on the grid, still unsaved, for review and Save.
        /// </summary>
        public void OfferDraftRecovery() => _recovery.Offer();

        internal void MarkGradesClean() => MarkGradesClean(resetHistory: true);

        /// <summary>Marks the grid as matching what is stored. After a load, save or discard the undo history starts again.</summary>
        private void MarkGradesClean(bool resetHistory)
        {
            if (resetHistory) History.Reset();
            if (!_gradesDirty) return;
            _gradesDirty = false;
            OnPropertyChanged(nameof(HasUnsavedGrades));
        }

        public static bool NeedsDiscardPrompt(bool dirty, int? currentRunId, int? nextRunId) =>
            dirty && currentRunId != nextRunId;

        private bool ConfirmDiscardUnsaved()
        {
            if (!_gradesDirty) return true;
            var discard = MessageBox.Show(
                Strings.Reactions_Msg_DiscardUnsavedReactionGrades,
                Strings.Reactions_Msg_UnsavedGrades, MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (discard != MessageBoxResult.Yes) return false;
            MarkGradesClean();
            Drafts.Delete();
            return true;
        }

        internal void SetSaveStatus(bool success, string message)
        {
            SaveStatusIsSuccess = success;
            SaveStatusMessage = message;
        }

        public ICommand LoadCommand { get; }
        public ICommand SaveCommand { get; }
        public ICommand SaveAnalyzeCommand { get; }
        public ICommand ClearCommand { get; }
        public ICommand FillNegativesCommand { get; }
        public ICommand AddRunCommand { get; }
        public ICommand DeleteRunCommand { get; }
        public ICommand UndoCommand { get; }
        public ICommand RedoCommand { get; }
        public ICommand ClearAllGradesCommand { get; }
        /// <summary>Opens the pop-out antigram; the view supplies the window (set by ReactionsView).</summary>
        public ICommand PopOutAntigramCommand { get; }
        /// <summary>Set by the view: shows the pop-out antigram window for this view model.</summary>
        public Action? ShowPopOutAntigram { get; set; }

        /// <summary>The grades offered in the grid's drop-downs: the lab's grade scale, in its order.</summary>
        public static string[] ReactionValues => CurrentScale.Grades.ToArray();

        /// <summary>Who is using the application; change commands are disabled while it may not record.</summary>
        private readonly ISessionContext _session;

        // ── Why tooltips on slashed antigen cells (round 2 #39) ──────────────

        private readonly AntibodyAnalyzer _analyzer;
        private (string Accession, string AnalyzedAt, AnalysisResult Result)? _whyCache;

        /// <summary>
        /// The last saved analysis of the selected specimen: the one the Analysis tab shows when it is this
        /// specimen, else read once (not saved again) and kept until the specimen is analyzed again.
        /// </summary>
        public AnalysisResult? LastAnalysisForWhy()
        {
            var specimen = SelectedSpecimen;
            if (specimen == null) return null;
            if (_main?.AnalysisVM?.LastResult is AnalysisResult shown &&
                string.Equals(shown.SpecimenId, specimen.AccessionNumber, StringComparison.Ordinal))
                return shown;
            if (specimen.LastAnalyzedAt is not string analyzedAt || _analyzer == null) return null;
            if (_whyCache is var (accession, at, cached) && accession == specimen.AccessionNumber && at == analyzedAt)
                return cached;
            try
            {
                var result = AnalyzerCalls.Analyze(_analyzer, specimen.AccessionNumber, updateDb: false);
                _whyCache = (specimen.AccessionNumber, analyzedAt, result);
                return result;
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException or ArgumentException)
            {
                AppLog.Error("Why tooltip: the last analysis could not be read", ex);
                return null;
            }
        }

        /// <summary>The Explain Analysis lines about anti-<paramref name="antigen"/> and this cell, or null without a saved analysis.</summary>
        public string? WhyRuledOut(string antigen, string cellNumber) =>
            WhyTooltip.ForCell(LastAnalysisForWhy(), antigen, SelectedRun?.PanelName ?? SelectedPanel?.Name, cellNumber);

        /// <param name="session">The session; the database's session when null.</param>
        public ReactionsViewModel(DatabaseService db, AntibodyAnalyzer analyzer, MainViewModel main, ISessionContext? session = null)
        {
            _db = db;
            _session = session ?? db.Session;
            _main = main;
            _analyzer = analyzer;
            Filter = new AntigramFilterViewModel(Rows);
            Compare = new RunCompareViewModel(db, Rows, Runs, () => SelectedRun);
            _save = new ReactionSaveFlow(this, db, analyzer, main);
            _runActions = new PanelRunActions(this, db, main);
            _recovery = new ReactionDraftRecovery(this, db, main);

            LoadCommand = new RelayCommand(LoadReactions,
                () => SelectedSpecimen != null && SelectedRun != null);
            SaveCommand = new RelayCommand(_save.SaveGradesOnly,
                () => _session.CanRecord && IsNotBusy && (SelectedSpecimen != null && SelectedRun != null && Rows.Count > 0));
            SaveAnalyzeCommand = new AsyncRelayCommand(_save.SaveAndAnalyzeAsync,
                () => _session.CanRecord && IsNotBusy && (SelectedSpecimen != null && SelectedRun != null && Rows.Count > 0));
            ClearCommand = new RelayCommand(_runActions.ClearReactions,
                () => _session.CanRecord && IsNotBusy && (SelectedSpecimen != null && SelectedRun != null));
            FillNegativesCommand = new RelayCommand(FillRemainingNegatives,
                () => _session.CanRecord && (Rows.Count > 0));
            AddRunCommand = new RelayCommand(_runActions.AddRun,
                () => _session.CanRecord && IsNotBusy && (SelectedSpecimen != null && SelectedPanel != null));
            DeleteRunCommand = new RelayCommand(_runActions.DeleteRun,
                () => _session.CanRecord && IsNotBusy && (SelectedRun != null && !(SelectedRun?.IsUntreated ?? true)));
            UndoCommand = new RelayCommand(Undo, () => _session.CanRecord && History.CanUndo);
            RedoCommand = new RelayCommand(Redo, () => _session.CanRecord && History.CanRedo);
            ClearAllGradesCommand = new RelayCommand(ClearAllGrades, () => _session.CanRecord && Rows.Count > 0);
            PopOutAntigramCommand = new RelayCommand(() => ShowPopOutAntigram?.Invoke(), () => ShowPopOutAntigram != null);
            History.Changed += (_, _) =>
            {
                (UndoCommand as RelayCommand)?.RaiseCanExecuteChanged();
                (RedoCommand as RelayCommand)?.RaiseCanExecuteChanged();
            };

            RefreshSpecimens();
        }

        public void ApplyColumnVisibilitySettings()
        {
            OnPropertyChanged(nameof(HideRuledOutAntigenColumns));
            OnPropertyChanged(nameof(ShowAntigramDosage));
            OnPropertyChanged(nameof(RuledOutAntigens));
        }

        public void SelectSpecimen(string accessionNumber)
        {
            if (_allSpecimens.Count == 0)
                LoadAllSpecimens();
            var match = _allSpecimens.FirstOrDefault(x => x.AccessionNumber == accessionNumber);
            if (match != null && !match.MatchesFilter(_specimenFilter))
            {
                _specimenFilter = string.Empty;
                OnPropertyChanged(nameof(SpecimenFilter));
            }
            ApplySpecimenFilter(accessionNumber);
        }

        public void RefreshSpecimens()
        {
            var s = SelectedSpecimen?.AccessionNumber;
            LoadAllSpecimens();
            ApplySpecimenFilter(s);
        }

        private void RefreshPanels()
        {
            var pid = SelectedPanel?.PanelId;
            Panels.Clear();
            if (SelectedSpecimen == null) return;

            // Show only panels linked to this specimen
            foreach (var p in _db.GetSpecimenPanels(SelectedSpecimen.AccessionNumber))
                Panels.Add(p);

            SelectedPanel = Panels.FirstOrDefault(p => p.PanelId == pid)
                ?? Panels.FirstOrDefault();
        }

        internal void RefreshRuns()
        {
            var rid = SelectedRun?.RunId;
            Runs.Clear();

            if (SelectedSpecimen == null || SelectedPanel == null)
            {
                SelectedRun = null;
                UpdateTreatmentBanner();
                return;
            }

            // Ensure the default (untreated) run exists
            _db.GetOrCreateDefaultRun(SelectedSpecimen.AccessionNumber, SelectedPanel.PanelId);

            foreach (var r in _db.GetPanelRuns(SelectedSpecimen.AccessionNumber, SelectedPanel.PanelId))
                Runs.Add(r);

            SelectedRun = Runs.FirstOrDefault(r => r.RunId == rid) ?? Runs.FirstOrDefault();
            UpdateTreatmentBanner();
            Compare.RefreshChoices();
        }

        private void UpdateTreatmentBanner()
        {
            var banner = TreatmentBanner.For(SelectedRun, AntigenConstants.GetAnalyzedAntigens(ExtraAntigens));
            TreatmentBannerText = banner.Text;
            DestroyedAntigens = banner.DestroyedAntigens;
            NonInterpretablePhases = banner.NonInterpretablePhases;
        }

        public void RefreshRuledOutAntigens()
        {
            if (SelectedSpecimen == null) { RuledOutAntigens = new(); return; }

            var runs = new List<RunRuleoutInput>();
            foreach (var runReactions in _db.GetAllSpecimenReactions(SelectedSpecimen.AccessionNumber).GroupBy(r => r.RunId))
            {
                // The run's treatment gates rule-outs
                var run = _db.GetPanelRun(runReactions.Key);
                if (run == null) continue;
                runs.Add(new RunRuleoutInput(CreateRunContext(run),
                    _db.GetPanelCells(run.PanelId).ToDictionary(c => c.CellNumber), runReactions.ToList()));
            }
            RuledOutAntigens = RuledOutAntigenColumns.Compute(runs, _db.GetAllRules(), AppSettings.Current.DefaultMinRuleoutCount);
        }

        private void RefreshExtraAntigens()
        {
            if (SelectedPanel == null)
            {
                ExtraAntigens = Array.Empty<string>();
                AntigenDisplayOrder = Array.Empty<string>();
                return;
            }
            ExtraAntigens = _db.GetPanelExtraAntigens(SelectedPanel.PanelId);
            var order = _db.GetPanelDisplayAntigens(SelectedPanel.PanelId);
            var cells = _db.GetPanelCells(SelectedPanel.PanelId);
            AntigenDisplayOrder = AntigensForReactions(order, cells, ShowAntigramDosage);
        }

        /// <summary>
        /// Antigen columns on the reactions grid. A column that is NT or blank
        /// on every cell is omitted. A typed minus keeps the column. Dosage
        /// grouping still applies to the columns that remain.
        /// </summary>
        public static IReadOnlyList<string> AntigensForReactions(
            IReadOnlyList<string> order,
            IReadOnlyList<PanelCell> cells,
            bool groupBySystem)
        {
            var typed = PanelCell.AntigensTypedOnAnyCell(order, cells);
            return groupBySystem ? AntigramDisplay.GroupBySystem(typed) : typed;
        }

        private RunContext CreateRunContext(PanelRun run) =>
            new(run, _db.GetPanelExtraAntigens(run.PanelId), _db.GetPanelTypedAntigens(run.PanelId));

        private void LoadAllSpecimens()
        {
            _allSpecimens = _db.GetActiveSpecimens();
        }

        private void ApplySpecimenFilter(string? preferredAccession = null)
        {
            preferredAccession ??= SelectedSpecimen?.AccessionNumber;
            Specimens.Clear();
            foreach (var sp in _allSpecimens.Where(s => s.MatchesFilter(_specimenFilter)))
                Specimens.Add(sp);
            SelectedSpecimen = Specimens.FirstOrDefault(x => x.AccessionNumber == preferredAccession)
                ?? Specimens.FirstOrDefault();
        }

        internal void LoadReactions()
        {
            if (SelectedSpecimen == null || SelectedRun == null)
            {
                Rows.Clear();
                Compare.Reset();
                Filter.Apply();
                RefreshEntryProgress();
                MarkGradesClean();
                return;
            }

            if (SelectedSpecimen.IsActive == false || SelectedPanel?.IsActive == false)
            {
                MessageBox.Show(ReactionMessages.InactiveItem(Strings.Reactions_Msg_Load, SelectedSpecimen.IsActive == false),
                    Strings.Reactions_Msg_InactiveItem, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SaveStatusMessage = string.Empty;
            Rows.Clear();

            // Read before the grades, so a change made after this point is detected on save (#22).
            LoadedRunVersion = _db.GetPanelRun(SelectedRun.RunId)?.RowVersion;
            var cells = _db.GetPanelCells(SelectedRun.PanelId);
            var reactions = _db.GetReactions(SelectedRun.RunId)
                .ToDictionary(r => r.CellNumber);
            var rules = _db.GetAllRules();
            var ctx = CreateRunContext(SelectedRun);

            foreach (var cell in cells)
            {
                reactions.TryGetValue(cell.CellNumber, out var rxn);
                Rows.Add(new ReactionRow(cell, rxn, rules, ctx, OnGradeEdited, OnRowEdit) { WhyProvider = WhyRuledOut });
            }

            UpdateTreatmentBanner();
            RefreshRuledOutAntigens();
            Compare.Rebuild();
            Filter.Apply();
            RefreshEntryProgress();
            MarkGradesClean();
            if (_main.SelectedTabIndex == 3)
                AnnounceStatus();
        }

        /// <summary>
        /// The run's row version when its grades were loaded or last saved here (#22). A save passes it
        /// back, so grades another workstation saved meanwhile are never silently overwritten.
        /// </summary>
        internal long? LoadedRunVersion { get; set; }

        /// <summary>After Clear: empties the grid and the banners, and recounts the rule-outs.</summary>
        internal void ClearGrid()
        {
            LoadedRunVersion = SelectedRun == null ? null : _db.GetPanelRun(SelectedRun.RunId)?.RowVersion;
            SaveStatusMessage = string.Empty;
            Rows.Clear();
            Compare.Reset();
            Filter.Apply();
            RefreshRuledOutAntigens();
            RefreshEntryProgress();
            MarkGradesClean();
        }

        public void AnnounceStatus() =>
            _main.SetStatus(ScreenStatus.Reactions(
                SelectedSpecimen?.AccessionNumber,
                SelectedRun?.PanelName,
                SelectedRun?.DisplayLabel,
                Rows.Count));

        private void FillRemainingNegatives()
        {
            if (Rows.Count == 0) return;
            int changed = 0;
            using (BeginEditBatch())
                foreach (var row in Rows)
                {
                    if (row.FillRemainingNegatives())
                        changed++;
                }
            Compare.Rebuild();
            Filter.Apply();
            RefreshEntryProgress();
            if (changed == 0)
            {
                _main.SetStatus(Strings.Reactions_Msg_NoNTPhasesLeftFill);
                return;
            }
            var msg = Strings.Format(nameof(Strings.Reactions_Msg_FilledRemainingNTPhasesNegativeCell), changed);
            _main.SetStatus(msg);
            SetSaveStatus(true, msg);
        }
    }
}

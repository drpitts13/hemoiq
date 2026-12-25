using System;
using System.Linq;
using System.Windows.Input;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    public class MainViewModel : BaseViewModel, IDisposable
    {
        public DatabaseService Database { get; }
        public AntibodyAnalyzer Analyzer { get; }

        public WorklistViewModel WorklistVM { get; }
        public SpecimensViewModel SpecimensVM { get; }
        public PanelsViewModel PanelsVM { get; }
        public ReactionsViewModel ReactionsVM { get; }
        public AnalysisViewModel AnalysisVM { get; }
        public ReportsViewModel ReportsVM { get; }
        public AnalyticsViewModel AnalyticsVM { get; }
        public SearchViewModel SearchVM { get; }
        public RulesViewModel RulesVM { get; }

        // Set by MainWindow after construction
        public ICommand? ExitCommand { get; set; }
        public ICommand? SaveCurrentCommand { get; set; }
        public ICommand? RefreshAllCommand { get; set; }
        public ICommand? NewItemCommand { get; set; }
        public ICommand? ShowManualCommand { get; set; }
        public ICommand? ShowShortcutsCommand { get; set; }
        public ICommand? ShowAboutCommand { get; set; }
        public ICommand? LoadDemoDataCommand { get; set; }
        public ICommand? ShowSettingsCommand { get; set; }
        public ICommand? ShowPurgeDatabaseCommand { get; set; }
        public ICommand? ShowOpenArchiveCommand { get; set; }
        public ICommand? ShowAuditLogCommand { get; set; }
        public ICommand? ExportConfigurationCommand { get; set; }
        public ICommand? ImportConfigurationCommand { get; set; }
        public ICommand? ShowConsistencyReportCommand { get; set; }
        public ICommand? GoToCommand { get; set; }

        // ── Status-bar alert: expiring/expired lots, expired-reagent use, data issues ──
        private ExpiryAlert _alert = ExpiryAlerts.Summarize(Array.Empty<WorklistItem>(), 14);
        public string AlertText => _alert.Text;
        public string AlertDetail => _alert.Detail;
        public bool HasAlerts => _alert.Any;
        public bool AlertUrgent => _alert.Urgent;

        public void UpdateAlerts(System.Collections.Generic.IReadOnlyList<WorklistItem> items)
        {
            _alert = ExpiryAlerts.Summarize(items, AppSettings.Current.ExpirationWarningDays);
            OnPropertyChanged(nameof(AlertText));
            OnPropertyChanged(nameof(AlertDetail));
            OnPropertyChanged(nameof(HasAlerts));
            OnPropertyChanged(nameof(AlertUrgent));
        }

        /// <summary>
        /// Runs the scheduled data-consistency check when a day has passed since the last run, and
        /// refreshes the Worklist and alert. Returns the result when it ran.
        /// </summary>
        public ConsistencyReportResult? RunScheduledChecks()
        {
            ConsistencyReportResult? result = null;
            try
            {
                result = ConsistencyReport.RunIfDue(Database, DateTime.UtcNow);
            }
            catch (Exception ex)
            {
                AppLog.Error("Scheduled data consistency check failed", ex);
            }
            WorklistVM.Refresh(); // also re-reads expiry, so a lot crossing midnight is flagged
            if (result is { Findings.Count: > 0 })
                SetStatus($"Scheduled data consistency check: {result.Findings.Count} finding(s). See the Worklist or Tools > Data Consistency Report.");
            return result;
        }

        private string _goToText = string.Empty;
        /// <summary>The Go to box: type or scan an accession, panel lot or MRN.</summary>
        public string GoToText
        {
            get => _goToText;
            set => SetField(ref _goToText, value ?? string.Empty);
        }

        /// <summary>
        /// Opens what a typed or scanned label refers to: a specimen (Specimens tab), a panel lot
        /// (Panels tab), or a patient MRN (Search tab, investigation search). Returns what happened.
        /// </summary>
        public BarcodeTarget GoTo(string scanned)
        {
            var target = BarcodeLookup.Resolve(Database, scanned);
            switch (target.Kind)
            {
                case BarcodeTargetKind.Specimen:
                    SelectedTabIndex = 1;
                    SpecimensVM.SelectSpecimen(target.Value);
                    break;
                case BarcodeTargetKind.Panel:
                    SelectedTabIndex = 2;
                    PanelsVM.SelectPanel(target.PanelId!.Value);
                    break;
                case BarcodeTargetKind.Patient:
                    SelectedTabIndex = 7;
                    SearchVM.InvestigationQuery = target.Value;
                    SearchVM.FromDate = null;
                    SearchVM.ToDate = null;
                    SearchVM.RunInvestigationSearch();
                    break;
            }
            SetStatus(target.Kind == BarcodeTargetKind.None
                ? $"'{scanned.Trim()}': {target.Description}."
                : $"Opened {target.Description}.");
            return target;
        }

        private string _statusText = "Ready";
        public string StatusText
        {
            get => _statusText;
            set => SetField(ref _statusText, value);
        }

        private int _selectedTabIndex;
        public int SelectedTabIndex
        {
            get => _selectedTabIndex;
            set => SetField(ref _selectedTabIndex, value);
        }

        public MainViewModel()
        {
            SettingsService.Load();
            Database = new DatabaseService();
            Analyzer = new AntibodyAnalyzer(Database);

            WorklistVM = new WorklistViewModel(Database, this);
            SpecimensVM = new SpecimensViewModel(Database, this);
            PanelsVM = new PanelsViewModel(Database, this);
            ReactionsVM = new ReactionsViewModel(Database, Analyzer, this);
            AnalysisVM = new AnalysisViewModel(Database, Analyzer, this);
            ReportsVM = new ReportsViewModel(Database, this);
            AnalyticsVM = new AnalyticsViewModel(Database, this);
            SearchVM = new SearchViewModel(Database, this);
            RulesVM = new RulesViewModel(Database, this);

            SpecimensVM.ShowInactive = AppSettings.Current.ShowInactiveByDefault;
            PanelsVM.ShowInactive = AppSettings.Current.ShowInactiveByDefault;
            ApplyDatabaseSizeLimit();
            AppSettings.Changed += OnSettingsChanged;
        }

        private void OnSettingsChanged(object? sender, EventArgs e)
        {
            SpecimensVM.ShowInactive = AppSettings.Current.ShowInactiveByDefault;
            PanelsVM.ShowInactive = AppSettings.Current.ShowInactiveByDefault;
            ReactionsVM.ApplyColumnVisibilitySettings();
            AnalysisVM.RefreshStaleState();
            WorklistVM.Refresh();
            ApplyDatabaseSizeLimit();
            NotifyCapacityIfNeeded();
        }

        public DatabaseCapacityStatus GetCapacityStatus()
        {
            var maxBytes = DatabaseCapacityStatus.BytesFromMb(AppSettings.Current.MaxDatabaseSizeMb);
            return Database.GetCapacityStatus(maxBytes);
        }

        public bool IsDatabaseNearCapacity => GetCapacityStatus().IsNearCapacity;

        public void ApplyDatabaseSizeLimit()
        {
            var maxBytes = DatabaseCapacityStatus.BytesFromMb(AppSettings.Current.MaxDatabaseSizeMb);
            Database.ApplyMaxPageCount(maxBytes);
        }

        public void NotifyCapacityIfNeeded()
        {
            var cap = GetCapacityStatus();
            if (!cap.IsNearCapacity) return;
            SetStatus(
                $"Database {cap.PercentUsed:0}% full ({DatabaseCapacityStatus.FormatBytes(cap.FileBytes)} / {DatabaseCapacityStatus.FormatBytes(cap.MaxBytes)})");
        }

        public void SetStatus(string message) => StatusText = message;

        private SessionInfo _session = SessionAccess.Current;
        public string SessionText => _session.Text;
        public string SessionDetail => _session.Detail;
        public bool SessionViewOnly => _session.ViewOnly;

        /// <summary>Re-reads who is signed in and what they may do; change commands follow on the next requery.</summary>
        public void RefreshSession()
        {
            _session = SessionAccess.Refresh(Database);
            OnPropertyChanged(nameof(SessionText));
            OnPropertyChanged(nameof(SessionDetail));
            OnPropertyChanged(nameof(SessionViewOnly));
            ReactionsVM.NotifySessionChanged();
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }

        /// <summary>
        /// Replace the status line with the screen the user just opened.
        /// </summary>
        public void AnnounceScreen(string? header)
        {
            switch (header)
            {
                case "Worklist": WorklistVM.AnnounceStatus(); break;
                case "Specimens": SpecimensVM.AnnounceStatus(); break;
                case "Panels": PanelsVM.AnnounceStatus(); break;
                case "Reactions": ReactionsVM.AnnounceStatus(); break;
                case "Analysis": AnalysisVM.AnnounceStatus(); break;
                case "Reports": ReportsVM.AnnounceStatus(); break;
                case "Analytics": AnalyticsVM.AnnounceStatus(); break;
                case "Search": SearchVM.AnnounceStatus(); break;
                case "Rules": RulesVM.AnnounceStatus(); break;
            }
        }

        public void RefreshAll()
        {
            RefreshSession();
            WorklistVM.Refresh();
            SpecimensVM.Refresh();
            PanelsVM.Refresh();
            ReactionsVM.RefreshSpecimens();
            AnalysisVM.Refresh();
            ReportsVM.Refresh();
            AnalyticsVM.Refresh();
            RulesVM.Refresh();
            SetStatus("All tabs refreshed");
        }

        public void NavigateToWorklistItem(WorklistItem item)
        {
            switch (item.TargetTab)
            {
                case "Reactions":
                    OpenSpecimenReactions(item.AccessionNumber);
                    break;
                case "Analysis":
                    OpenSpecimenAnalysis(item.AccessionNumber);
                    break;
                case "Panels":
                    SelectedTabIndex = 2;
                    if (item.PanelId is int pid)
                        PanelsVM.SelectPanel(pid);
                    break;
                case "Rules":
                    SelectedTabIndex = 8;
                    break;
                default:
                    SelectedTabIndex = 1;
                    if (item.AccessionNumber != null)
                        SpecimensVM.SelectSpecimen(item.AccessionNumber);
                    break;
            }
        }

        public void OpenSpecimenReactions(string? accessionNumber)
        {
            SelectedTabIndex = 3;
            if (accessionNumber != null)
                ReactionsVM.SelectSpecimen(accessionNumber);
        }

        public void OpenSpecimenAnalysis(string? accessionNumber)
        {
            SelectedTabIndex = 4;
            if (accessionNumber != null)
                AnalysisVM.SelectSpecimen(accessionNumber);
        }

        public void OpenSpecimenReport(string? accessionNumber, string reportType = "Clinical Identification")
        {
            SelectedTabIndex = 5;
            if (accessionNumber != null)
                ReportsVM.SelectSpecimen(accessionNumber, reportType);
        }

        public void OpenPanel(
            int panelId,
            string? cellNumber = null,
            string? antigen = null,
            IReadOnlyList<string>? searchAntigens = null)
        {
            SelectedTabIndex = 2;
            PanelsVM.SelectPanel(panelId, cellNumber, antigen, searchAntigens);
        }

        public void Dispose()
        {
            AppSettings.Changed -= OnSettingsChanged;
            Database?.Dispose();
        }
    }
}

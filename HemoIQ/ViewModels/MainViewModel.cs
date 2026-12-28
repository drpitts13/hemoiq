using HemoIQ.Resources;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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
        public ReportService Reports { get; }

        /// <summary>The workstation settings (the same instance the <see cref="AppSettings"/> facade reads).</summary>
        public ISettingsProvider Settings { get; }

        /// <summary>Who is using the application.</summary>
        public ISessionContext Session { get; }

        public WorklistViewModel WorklistVM { get; }
        public SpecimensViewModel SpecimensVM { get; }
        public PanelsViewModel PanelsVM { get; }
        public ReactionsViewModel ReactionsVM { get; }
        public AnalysisViewModel AnalysisVM { get; }
        public ReportsViewModel ReportsVM { get; }
        public AnalyticsViewModel AnalyticsVM { get; }
        public SearchViewModel SearchVM { get; }
        public RulesViewModel RulesVM { get; }
        public HomeViewModel HomeVM { get; }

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
        public ICommand? ShowAntigenNegativeCalculatorCommand { get; set; }
        public ICommand? ImportGenotypeReportCommand { get; set; }
        public ICommand? GoToCommand { get; set; }
        public ICommand? VerifyAuditLogCommand { get; set; }
        public ICommand? ExportAuditChainHeadCommand { get; set; }
        public ICommand? StartNewAuditKeyCommand { get; set; }
        public ICommand? SwitchUserCommand { get; set; }
        public ICommand? ChangePasswordCommand { get; set; }
        public ICommand DismissExternalChangeCommand => _dismissExternalChange ??= new RelayCommand(DismissExternalChangeWarning);
        private ICommand? _dismissExternalChange;
        public ICommand? BackUpNowCommand { get; set; }
        public ICommand? ShowRolePermissionsCommand { get; set; }

        /// <summary>Tools &gt; Database Connection: local SQLite file or shared SQL Server (#44).</summary>
        public ICommand? ShowDatabaseConnectionCommand { get; set; }

        /// <summary>Tools &gt; Copy SQLite Data to SQL Server: the one-time move to a shared database (#44).</summary>
        public ICommand? ShowCopyToSqlServerCommand { get; set; }
        public ICommand? ExportDeidentifiedCommand { get; set; }

        /// <summary>Asks for the Windows password at Confirm ID and supervisor review when the lab requires it (#14).</summary>
        public ReauthenticationGate Reauth { get; }
        public ICommand? ShowCommandPaletteCommand { get; set; }

        public ICommand? ShowLisMessageLogCommand { get; set; }
        public ICommand? CheckForUpdatesCommand { get; set; }

        /// <summary>Writes the final identification to the LIS outbound folder (HL7 v2.5 ORU^R01).</summary>
        public Services.Lis.LisExportService Lis { get; }
        /// <summary>HL7 ADT and order messages from the inbound folder (#26).</summary>
        public Services.Lis.Hl7InboundService Inbound { get; }
        /// <summary>The nightly CSV export of the previous day (#33).</summary>
        public Services.Exports.NightlyExportService NightlyExports { get; }

        private int _inboundRunning;

        /// <summary>
        /// Reads waiting HL7 inbound messages in the background (#26) when inbound is on and the signed-in
        /// user may record results. Says on the status bar how many were applied or refused.
        /// </summary>
        public async Task ProcessInboundAsync()
        {
            if (!Inbound.IsEnabled || !Session.CanRecord || Inbound.PendingFiles().Count == 0) return;
            if (System.Threading.Interlocked.Exchange(ref _inboundRunning, 1) == 1) return;
            try
            {
                var results = await Task.Run(() =>
                {
                    try { return Inbound.ProcessPending(); }
                    catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or System.IO.IOException)
                    {
                        AppLog.Error("HL7 inbound processing failed", ex);
                        return (IReadOnlyList<Services.Lis.Hl7InboundResult>)Array.Empty<Services.Lis.Hl7InboundResult>();
                    }
                });
                if (results.Count == 0) return;
                var refused = results.Count(r => !r.Accepted);
                SetStatus(Strings.Format(nameof(Strings.Main_Msg_HL7InboundMessageSApplied), results.Count - refused) +
                          (refused > 0 ? Strings.Format(nameof(Strings.Main_Msg_RefusedSeeToolsLISMessageLog), refused) : "."));
                if (results.Any(r => r.Accepted && r.Accession != null)) await WorklistVM.RefreshAsync();
            }
            finally
            {
                System.Threading.Interlocked.Exchange(ref _inboundRunning, 0);
            }
        }

        /// <summary>The opt-in check for a newer signed release.</summary>
        public Services.Updates.UpdateCheckService Updates { get; }

        /// <summary>Per-user workstation state: layout memory (round 2 #43) and dismissed notifications (#42).</summary>
        public UserStateStore UserState { get; }

        /// <summary>The signed-in user's layout memory (column widths, splitters, last tabs, grid zoom, window bounds).</summary>
        public UserLayout UserLayout { get; }

        /// <summary>The bell: notifications of the signed-in user (round 2 #42).</summary>
        public NotificationsViewModel Notifications { get; }

        /// <summary>Tools &gt; Reset Layout (round 2 #43).</summary>
        public ICommand? ResetLayoutCommand { get; set; }

        /// <summary>Tools &gt; Notifications (round 2 #42): opens the bell's list.</summary>
        public ICommand? ShowNotificationsCommand { get; set; }

        /// <summary>Tools &gt; Lab Setup Wizard (round 2 #38).</summary>
        public ICommand? ShowSetupWizardCommand { get; set; }

        /// <summary>Records the outcome of an update check for the notifications centre.</summary>
        public void NoteUpdateCheck(Services.Updates.UpdateCheckResult result)
        {
            if (result == null) return;
            if (result.UpdateAvailable && result.Manifest != null)
                Notifications.UpdateAvailable(result.Manifest.Version, result.Message);
            else if (result.Outcome == Services.Updates.UpdateCheckOutcome.UpToDate)
                Notifications.UpdateAvailable(null, null);
        }

        /// <summary>Opens the screen a notification is about.</summary>
        private void OpenNotification(AppNotification notification)
        {
            if (notification.Kind == NotificationKind.UpdateAvailable)
            {
                if (CheckForUpdatesCommand?.CanExecute(null) == true) CheckForUpdatesCommand.Execute(null);
                return;
            }
            if (notification.Source is not WorklistItem item) return;
            if (item.TargetTab == "Worklist")
            {
                SelectedTabIndex = MainTabs.Worklist;
                WorklistVM.SelectedItem = WorklistVM.Items.FirstOrDefault(i => NotificationCentre.IdFor(i) == notification.Id) ?? WorklistVM.SelectedItem;
                return;
            }
            NavigateToWorklistItem(item);
        }

        public ICommand? ShowTrainingModeCommand { get; set; }
        public ICommand? ShowCompetencyResultsCommand { get; set; }

        /// <summary>Tools &gt; Proficiency Testing (CAP surveys, #50).</summary>
        public ICommand? ShowProficiencyCommand { get; set; }

        /// <summary>Tools &gt; Validation Report (IQ/OQ evidence, #45).</summary>
        public ICommand? ShowValidationReportCommand { get; set; }

        /// <summary>Help &gt; Create Diagnostics Bundle (#47).</summary>
        public ICommand? CreateDiagnosticsBundleCommand { get; set; }
        public ICommand? ShowTrainingCasesCommand { get; set; }
        public ICommand? LeaveTrainingCommand { get; set; }

        /// <summary>The competency session when this is the training window; null for the laboratory database.</summary>
        public TrainingSession? Training { get; }

        /// <summary>True in the training window: the database is a training workspace, never patient data.</summary>
        public bool IsTrainingMode => Training != null;

        public string TrainingBannerText => Training == null ? string.Empty
            : HemoIQ.Localization.LocalizedStrings.Instance.Format(nameof(HemoIQ.Resources.Strings.Main_TrainingBanner), Training.TraineeLogin);

        // ── Status-bar alert: expiring/expired lots, expired-reagent use, data issues ──
        private ExpiryAlert _alert = ExpiryAlerts.Summarize(Array.Empty<WorklistItem>(), 14);
        public string AlertText => _alert.Text;
        public string AlertDetail => _alert.Detail;
        public bool HasAlerts => _alert.Any;
        public bool AlertUrgent => _alert.Urgent;

        public void UpdateAlerts(System.Collections.Generic.IReadOnlyList<WorklistItem> items)
        {
            _alert = ExpiryAlerts.Summarize(items, (Settings ?? AppSettings.Instance).Current.ExpirationWarningDays);
            OnPropertyChanged(nameof(AlertText));
            OnPropertyChanged(nameof(AlertDetail));
            OnPropertyChanged(nameof(HasAlerts));
            OnPropertyChanged(nameof(AlertUrgent));
            Notifications?.UpdateFromWorklist(items);
            // Home summarizes the Worklist: refresh it after each Worklist refresh while it is showing.
            if (HomeVM != null && SelectedTabIndex == MainTabs.Home)
                RefreshHomeInBackground();
        }

        // async void: started from a synchronous notification; failures are logged, never lost.
        private async void RefreshHomeInBackground()
        {
            // The background refresh returns to the UI thread through its synchronization context;
            // without one (a window built but never shown) refresh on this thread instead.
            if (System.Threading.SynchronizationContext.Current == null)
            {
                HomeVM.Refresh();
                return;
            }
            try
            {
                await HomeVM.RefreshAsync();
            }
            catch (Exception ex)
            {
                AppLog.Error("Home refresh failed", ex);
            }
        }

        /// <summary>Opens the Worklist showing only <paramref name="category"/> (Incomplete, Stale, Expiring, Expired, Review).</summary>
        public void OpenWorklistCategory(string category)
        {
            WorklistVM.ShowOnlyCategory(category);
            SelectedTabIndex = MainTabs.Worklist;
        }

        public void OpenSpecimen(string accession)
        {
            SelectedTabIndex = MainTabs.Specimens;
            SpecimensVM.SelectSpecimen(accession);
        }

        /// <summary>Opens the Specimens tab and its New specimen dialog.</summary>
        public void StartNewSpecimen()
        {
            SelectedTabIndex = MainTabs.Specimens;
            if (SpecimensVM.AddCommand.CanExecute(null)) SpecimensVM.AddCommand.Execute(null);
        }

        /// <summary>Opens the Panels tab and its panel import.</summary>
        public void StartPanelImport()
        {
            SelectedTabIndex = MainTabs.Panels;
            if (PanelsVM.ImportCsvCommand.CanExecute(null)) PanelsVM.ImportCsvCommand.Execute(null);
        }

        /// <summary>
        /// Runs the scheduled data-consistency check when a day has passed since the last run, and
        /// refreshes the Worklist and alert. Returns the result when it ran.
        /// </summary>
        public ConsistencyReportResult? RunScheduledChecks()
        {
            var result = RunConsistencyCheckIfDue(Database);
            WorklistVM.Refresh(); // also re-reads expiry, so a lot crossing midnight is flagged
            ReportScheduledCheck(result);
            return result;
        }

        /// <summary>
        /// <see cref="RunScheduledChecks"/> with the check and the Worklist query on a background
        /// thread, so the window stays responsive; the status bar shows the work.
        /// </summary>
        public async Task<ConsistencyReportResult?> RunScheduledChecksAsync()
        {
            ConsistencyReportResult? result;
            using (BeginBusy(Strings.Main_Msg_RunningScheduledDataConsistencyCheck))
                result = await Task.Run(() => RunConsistencyCheckIfDue(Database));
            await WorklistVM.RefreshAsync();
            ReportScheduledCheck(result);
            return result;
        }

        private ConsistencyReportResult? RunConsistencyCheckIfDue(DatabaseService db)
        {
            RunBackupIfDue(db);
            try
            {
                if (NightlyExports.RunIfDue() is { Error: string error })
                    _pendingBackupMessage ??= Strings.Main_Msg_NightlyExportFailed + error;
            }
            catch (Exception ex)
            {
                AppLog.Error("Nightly export failed", ex);
            }
            try
            {
                return ConsistencyReport.RunIfDue(db, DateTime.UtcNow);
            }
            catch (Exception ex)
            {
                AppLog.Error("Scheduled data consistency check failed", ex);
                return null;
            }
        }

        // ── Scheduled backups (#18) ─────────────────────────────────────────

        /// <summary>Runs an automatic backup when one is due (on the housekeeping thread); records the outcome.</summary>
        private void RunBackupIfDue(DatabaseService db)
        {
            try
            {
                if (BackupService.RunIfDue(db, Settings.Current, DateTime.UtcNow) is BackupResult { Success: false } failed)
                    _pendingBackupMessage = failed.Message;
            }
            catch (Exception ex)
            {
                AppLog.Error("Scheduled backup failed", ex);
            }
        }

        private volatile string? _pendingBackupMessage;

        private string _backupStatusText = Strings.Main_Msg_BackUpDatabaseNowVerifyCopy;
        /// <summary>The last backup's time and outcome, for the Tools menu and Preferences.</summary>
        public string BackupStatusText
        {
            get => _backupStatusText;
            private set => SetField(ref _backupStatusText, value);
        }

        /// <summary>Re-reads the last backup outcome from the audit log.</summary>
        public void RefreshBackupStatus() =>
            BackupStatusText = BackupService.Status(Database, Settings.Current, DateTime.UtcNow).Text;

        /// <summary>Tools > Back Up Now: backup and test restore off the UI thread.</summary>
        public async Task<BackupResult> BackUpNowAsync()
        {
            BackupResult result;
            using (BeginBusy(Strings.Main_Msg_BackingUpDatabaseVerifyingCopy))
                result = await Task.Run(() => BackupService.RunBackup(Database, Settings.Current, DateTime.Now, scheduled: false));
            RefreshBackupStatus();
            await WorklistVM.RefreshAsync();
            SetStatus(result.Message);
            return result;
        }

        private void ReportScheduledCheck(ConsistencyReportResult? result)
        {
            if (result is { Findings.Count: > 0 })
                SetStatus(Strings.Format(nameof(Strings.Main_Msg_ScheduledDataConsistencyCheckFindingS), result.Findings.Count));
            RefreshBackupStatus();
            if (_pendingBackupMessage is string backup)
            {
                _pendingBackupMessage = null;
                SetStatus(backup + Strings.Main_Msg_SeeWorklist);
            }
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
                    SelectedTabIndex = MainTabs.Specimens;
                    SpecimensVM.SelectSpecimen(target.Value);
                    break;
                case BarcodeTargetKind.Panel:
                    SelectedTabIndex = MainTabs.Panels;
                    PanelsVM.SelectPanel(target.PanelId!.Value);
                    break;
                case BarcodeTargetKind.Patient:
                    SelectedTabIndex = MainTabs.Search;
                    SearchVM.InvestigationQuery = target.Value;
                    SearchVM.FromDate = null;
                    SearchVM.ToDate = null;
                    SearchVM.RunInvestigationSearch();
                    break;
            }
            SetStatus(target.Kind == BarcodeTargetKind.None
                ? $"'{scanned.Trim()}': {target.Description}."
                : Strings.Format(nameof(Strings.Main_Msg_Opened), target.Description));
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

        /// <summary>
        /// Built by the composition root (<see cref="AppServices"/>). The tab view models are created
        /// here rather than resolved from the container because each needs this view model as its
        /// owner (navigation and the status bar); they receive the same injected services.
        /// </summary>
        public MainViewModel(DatabaseService database, AntibodyAnalyzer analyzer, ReportService reports,
            ISettingsProvider settings, ISessionContext session, ReauthenticationGate? reauth = null,
            Services.Lis.LisExportService? lis = null, Services.Updates.UpdateCheckService? updates = null,
            TrainingSession? training = null, Services.Lis.Hl7InboundService? inbound = null,
            Services.Exports.NightlyExportService? nightly = null, UserStateStore? userState = null)
        {
            Training = training;
            UserState = userState ?? new UserStateStore();
            UserLayout = new UserLayout(UserState, () => Session?.CurrentLogin ?? "");
            Notifications = new NotificationsViewModel(UserState, () => Session?.CurrentLogin ?? "", OpenNotification);
            if (training != null && !database.IsTrainingDatabase)
                throw new InvalidOperationException("Training mode must run on a training workspace database.");
            Database = database ?? throw new ArgumentNullException(nameof(database));
            Analyzer = analyzer ?? throw new ArgumentNullException(nameof(analyzer));
            Reports = reports ?? throw new ArgumentNullException(nameof(reports));
            Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            Session = session ?? throw new ArgumentNullException(nameof(session));
            Reauth = reauth ?? new ReauthenticationGate(new WindowsReauthenticator(), Settings);
            _session = session.Info;
            Lis = lis ?? new Services.Lis.LisExportService(Database, Settings);
            Updates = updates ?? new Services.Updates.UpdateCheckService(Settings);
            Inbound = inbound ?? new Services.Lis.Hl7InboundService(Database, Settings);
            NightlyExports = nightly ?? new Services.Exports.NightlyExportService(Database, Settings);

            WorklistVM = new WorklistViewModel(Database, this, Session);
            SpecimensVM = new SpecimensViewModel(Database, this, Session);
            PanelsVM = new PanelsViewModel(Database, this, Session);
            ReactionsVM = new ReactionsViewModel(Database, Analyzer, this, Session);
            AnalysisVM = new AnalysisViewModel(Database, Analyzer, this, Session);
            ReportsVM = new ReportsViewModel(Database, this, Reports, Lis);
            AnalyticsVM = new AnalyticsViewModel(Database, this);
            SearchVM = new SearchViewModel(Database, this, Session);
            RulesVM = new RulesViewModel(Database, this, Session);
            HomeVM = new HomeViewModel(Database, this, Session);

            SpecimensVM.ShowInactive = Settings.Current.ShowInactiveByDefault;
            PanelsVM.ShowInactive = Settings.Current.ShowInactiveByDefault;
            ApplyDatabaseSizeLimit();
            Settings.Changed += OnSettingsChanged;
        }

        private void OnSettingsChanged(object? sender, EventArgs e)
        {
            SpecimensVM.ShowInactive = Settings.Current.ShowInactiveByDefault;
            PanelsVM.ShowInactive = Settings.Current.ShowInactiveByDefault;
            ReactionsVM.ApplyColumnVisibilitySettings();
            AnalysisVM.RefreshStaleState();
            WorklistVM.Refresh();
            ApplyDatabaseSizeLimit();
            NotifyCapacityIfNeeded();
        }

        public DatabaseCapacityStatus GetCapacityStatus()
        {
            var maxBytes = DatabaseCapacityStatus.BytesFromMb(Settings.Current.MaxDatabaseSizeMb);
            return Database.GetCapacityStatus(maxBytes);
        }

        public bool IsDatabaseNearCapacity => GetCapacityStatus().IsNearCapacity;

        public void ApplyDatabaseSizeLimit()
        {
            var maxBytes = DatabaseCapacityStatus.BytesFromMb(Settings.Current.MaxDatabaseSizeMb);
            Database.ApplyMaxPageCount(maxBytes);
        }

        public void NotifyCapacityIfNeeded()
        {
            var cap = GetCapacityStatus();
            if (!cap.IsNearCapacity) return;
            SetStatus(
                Strings.Format(nameof(Strings.Main_Msg_DatabaseFull), cap.PercentUsed, DatabaseCapacityStatus.FormatBytes(cap.FileBytes), DatabaseCapacityStatus.FormatBytes(cap.MaxBytes)));
        }

        public void SetStatus(string message) => StatusText = message;

        private SessionInfo _session;
        public string SessionText => _session.Text;
        public string SessionDetail => _session.Detail;
        public bool SessionViewOnly => _session.ViewOnly;

        /// <summary>Re-reads who is signed in and what they may do; change commands follow on the next requery.</summary>
        public void RefreshSession()
        {
            _session = Session.Refresh(Database);
            OnPropertyChanged(nameof(SessionText));
            OnPropertyChanged(nameof(SessionDetail));
            OnPropertyChanged(nameof(SessionViewOnly));
            ReactionsVM.NotifySessionChanged();
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }

        // ── Live refresh on a shared SQL Server database (#21) ───────────────

        private DateTime _lastExternalPollUtc = DateTime.MinValue;
        private bool _externalPollRunning;
        private string? _externalChangeWarning;

        /// <summary>A warning that the record open here was changed at another workstation; null when none.</summary>
        public string? ExternalChangeWarning
        {
            get => _externalChangeWarning;
            private set
            {
                if (SetField(ref _externalChangeWarning, value)) OnPropertyChanged(nameof(HasExternalChangeWarning));
            }
        }

        public bool HasExternalChangeWarning => !string.IsNullOrEmpty(_externalChangeWarning);

        /// <summary>Hides the warning banner (the person has seen it, or reopened the record).</summary>
        public void DismissExternalChangeWarning() => ExternalChangeWarning = null;

        /// <summary>
        /// Called by the main window's housekeeping timer: on a SQL Server database, every
        /// <see cref="Models.LabSettings.LiveRefreshSeconds"/> seconds (0 = off), reads the changes other
        /// workstations made (off the UI thread) and applies them. A no-op on SQLite.
        /// </summary>
        public async Task PollExternalChangesAsync(DateTime nowUtc)
        {
            var seconds = Settings.Current.LiveRefreshSeconds;
            if (!Database.IsSqlServer || seconds <= 0 || _externalPollRunning ||
                nowUtc - _lastExternalPollUtc < TimeSpan.FromSeconds(seconds)) return;
            _externalPollRunning = true;
            _lastExternalPollUtc = nowUtc;
            try
            {
                var changes = await Database.RunAsync(db => db.PollExternalChanges());
                ApplyExternalChanges(changes);
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException or TimeoutException)
            {
                // The server may be briefly unreachable; the next tick tries again.
                AppLog.Info("Live refresh: could not read changes from other workstations: " + ex.Message);
            }
            finally
            {
                _externalPollRunning = false;
            }
        }

        /// <summary>
        /// Refreshes the lists the changes affect and warns when the record open here changed. Never reloads
        /// what is being edited (unsaved grades, panel typing): those saves are checked by row version (#22).
        /// </summary>
        public LiveRefreshPlan ApplyExternalChanges(IReadOnlyList<DatabaseChange> changes)
        {
            ArgumentNullException.ThrowIfNull(changes);
            var open = SelectedTabIndex switch
            {
                MainTabs.Reactions => ReactionsVM.SelectedSpecimen?.AccessionNumber,
                MainTabs.Analysis => AnalysisVM.SelectedSpecimen?.AccessionNumber,
                _ => SpecimensVM.SelectedSpecimen?.AccessionNumber,
            };
            var plan = LiveRefresh.Plan(changes, open, SelectedTabIndex == MainTabs.Panels ? PanelsVM.SelectedPanel?.PanelId : null);
            if (!plan.Any) return plan;
            if (plan.UsersChanged) RefreshSession();
            if (plan.Specimens.Count > 0 || plan.Patients.Count > 0)
            {
                WorklistVM.Refresh();
                SpecimensVM.Refresh();
                ReactionsVM.RefreshSpecimens();
                if (SelectedTabIndex == MainTabs.Home) HomeVM.Refresh();
            }
            if (plan.Panels.Count > 0 && !PanelsVM.IsEditingAntigens) PanelsVM.Refresh();
            if (plan.RulesChanged) RulesVM.Refresh();
            if (plan.OpenRecordWarning != null) ExternalChangeWarning = plan.OpenRecordWarning;
            var count = plan.Specimens.Count + plan.Panels.Count + plan.Patients.Count;
            SetStatus(Strings.Format(nameof(Strings.Main_Msg_UpdatedChangesOtherWorkstationsRecordS), count) +
                      (plan.RulesChanged ? Strings.Main_Msg_Rules : "") + (plan.UsersChanged ? Strings.Main_Msg_Users : "") + ").");
            return plan;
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
                case "Home": HomeVM.AnnounceStatus(); break;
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
            HomeVM.Refresh();
            SetStatus(Strings.Main_Msg_AllTabsRefreshed);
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
                    SelectedTabIndex = MainTabs.Panels;
                    if (item.PanelId is int pid)
                        PanelsVM.SelectPanel(pid);
                    break;
                case "Rules":
                    SelectedTabIndex = MainTabs.Rules;
                    break;
                default:
                    SelectedTabIndex = MainTabs.Specimens;
                    if (item.AccessionNumber != null)
                        SpecimensVM.SelectSpecimen(item.AccessionNumber);
                    break;
            }
        }

        public void OpenSpecimenReactions(string? accessionNumber)
        {
            SelectedTabIndex = MainTabs.Reactions;
            if (accessionNumber != null)
                ReactionsVM.SelectSpecimen(accessionNumber);
        }

        public void OpenSpecimenAnalysis(string? accessionNumber)
        {
            SelectedTabIndex = MainTabs.Analysis;
            if (accessionNumber != null)
                AnalysisVM.SelectSpecimen(accessionNumber);
        }

        public void OpenSpecimenReport(string? accessionNumber, string reportType = "Clinical Identification")
        {
            SelectedTabIndex = MainTabs.Reports;
            if (accessionNumber != null)
                ReportsVM.SelectSpecimen(accessionNumber, reportType);
        }

        public void OpenPanel(
            int panelId,
            string? cellNumber = null,
            string? antigen = null,
            IReadOnlyList<string>? searchAntigens = null)
        {
            SelectedTabIndex = MainTabs.Panels;
            PanelsVM.SelectPanel(panelId, cellNumber, antigen, searchAntigens);
        }

        public void Dispose()
        {
            if (Settings != null)
                Settings.Changed -= OnSettingsChanged;
            Lis?.Dispose();
            Updates?.Dispose();
            Database?.Dispose();
        }
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using HemoIQ.Help;
using HemoIQ.Models;
using HemoIQ.Resources;
using HemoIQ.Services;
using HemoIQ.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace HemoIQ
{
    public partial class MainWindow : Window
    {
        private MainViewModel ViewModel => (MainViewModel)DataContext;

        /// <summary>
        /// For callers outside the composition root (the smoke test): builds the application's
        /// services itself. Disposing the view model disposes the database.
        /// </summary>
        public MainWindow()
            : this(AppServices.Build().GetRequiredService<MainViewModel>())
        {
        }

        /// <summary>For tests: a laboratory (not UI-test) window on <paramref name="vm"/>.</summary>
        public MainWindow(MainViewModel vm)
            : this(vm, LaunchOptions.Normal)
        {
        }

        /// <summary>The command line of this run (#44): a UI-automation run suppresses first-run prompts and the quit confirmation.</summary>
        private readonly LaunchOptions _launch;

        /// <summary>Resolved from <see cref="AppServices"/> by <see cref="App.OnStartup"/>.</summary>
        public MainWindow(MainViewModel vm, LaunchOptions launch)
        {
            ArgumentNullException.ThrowIfNull(vm);
            ArgumentNullException.ThrowIfNull(launch);
            _launch = launch;
            InitializeComponent();
            if (launch.IsUiTest) Title += " — UI TEST (throwaway database)";
            DataContext = vm;

            // Wire commands onto the VM
            vm.ExitCommand = new RelayCommand(Close);
            vm.SaveCurrentCommand = new RelayCommand(SaveCurrent);
            vm.RefreshAllCommand = new RelayCommand(vm.RefreshAll, () => vm.IsNotBusy);
            vm.NewItemCommand = new RelayCommand(NewItem);
            vm.ShowManualCommand = new RelayCommand(HelpService.ShowManual);
            vm.ShowShortcutsCommand = new RelayCommand(ShowShortcuts);
            BuildHelpTopicsMenu();
            vm.ShowAboutCommand = new RelayCommand(ShowAbout);
            vm.LoadDemoDataCommand = new RelayCommand(LoadDemoData);
            vm.ShowSettingsCommand = new RelayCommand(ShowSettings);
            vm.ShowPurgeDatabaseCommand = new RelayCommand(ShowPurgeDatabase);
            vm.ShowOpenArchiveCommand = new RelayCommand(ShowOpenArchive);
            vm.ShowAuditLogCommand = new RelayCommand(ShowAuditLog);
            vm.ExportConfigurationCommand = new RelayCommand(ExportConfiguration);
            vm.ImportConfigurationCommand = new RelayCommand(ImportConfiguration);
            vm.ShowConsistencyReportCommand = new AsyncRelayCommand(ShowConsistencyReportAsync);
            vm.ImportGenotypeReportCommand = new RelayCommand(() =>
                new Views.Dialogs.GenotypeImportDialog(ViewModel.Database, ViewModel.SpecimensVM.SelectedSpecimen?.Mrn) { Owner = this }.ShowDialog());
            vm.ShowAntigenNegativeCalculatorCommand = new RelayCommand(
                () => new Views.Dialogs.AntigenNegativeCalculatorDialog { Owner = this }.ShowDialog());
            vm.GoToCommand = new RelayCommand(() => { GoToBox.Focus(); GoToBox.SelectAll(); });
            vm.VerifyAuditLogCommand = new AsyncRelayCommand(VerifyAuditLogAsync);
            vm.BackUpNowCommand = new AsyncRelayCommand(BackUpNowAsync);
            vm.ExportAuditChainHeadCommand = new RelayCommand(ExportAuditChainHead);
            vm.StartNewAuditKeyCommand = new RelayCommand(StartNewAuditKey);
            vm.SwitchUserCommand = new RelayCommand(SwitchUser, () => ViewModel.Database.InAppAccountsEnabled && !_lock.IsLocked);
            vm.ChangePasswordCommand = new RelayCommand(ChangePassword,
                () => ViewModel.Database.InAppAccountsEnabled && !string.IsNullOrEmpty(ViewModel.Session.CurrentLogin));
            vm.ShowRolePermissionsCommand = new RelayCommand(ShowRolePermissions);
            vm.ShowDatabaseConnectionCommand = new RelayCommand(() =>
                new Views.Dialogs.DatabaseConnectionDialog(ViewModel.Database, Data.Providers.DatabaseConnectionStore.Load()) { Owner = this }.ShowDialog());
            vm.ShowCopyToSqlServerCommand = new RelayCommand(() =>
                new Views.Dialogs.CopyToSqlServerDialog(ViewModel.Database, Data.Providers.DatabaseConnectionStore.Load()) { Owner = this }.ShowDialog());
            vm.ExportDeidentifiedCommand = new RelayCommand(ExportDeidentified);
            vm.ShowCommandPaletteCommand = new RelayCommand(OpenPalette, () => !_lock.IsLocked);
            WireLayoutAndNotifications(vm); // before the palette reads the menu commands
            BuildPaletteRegistry();
            vm.ShowLisMessageLogCommand = new RelayCommand(ShowLisMessageLog);
            vm.CheckForUpdatesCommand = new AsyncRelayCommand(CheckForUpdatesAsync);

            WireTrainingCommands(vm);
            WireOperationsCommands(vm);

            // Inactivity lock and the barcode-scan listener see all input to this window.
            InputManager.Current.PreProcessInput += OnPreProcessInput;
            PreviewTextInput += OnScanTextInput;
            PreviewKeyDown += OnWindowPreviewKeyDown;
            _housekeeping.Tick += OnHousekeepingTick;

            Loaded += MainWindow_Loaded;

            Closing += (s, e) =>
            {
                if (vm.IsTrainingMode)
                {
                    ConfirmLeaveTraining(vm, e);
                    return;
                }
                if (_launch.IsUiTest)
                {
                    // UI automation closes the window itself; nothing here is laboratory data.
                    vm.ReactionsVM.DiscardDraft();
                    _housekeeping.Stop();
                    InputManager.Current.PreProcessInput -= OnPreProcessInput;
                    HelpService.Close();
                    vm.Dispose();
                    return;
                }
                var unsaved = UnsavedWorkGuard.QuitWarning(
                    vm.ReactionsVM.UnsavedGradesDescription,
                    vm.PanelsVM.IsEditingAntigens ? vm.PanelsVM.SelectedPanel?.Name ?? "(selected panel)" : null);
                if (unsaved != null
                        ? MessageBox.Show(unsaved, "Unsaved work", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                              MessageBoxResult.No) != MessageBoxResult.Yes
                        : MessageBox.Show("Quit the application?", "Confirm",
                              MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    e.Cancel = true;
                else
                {
                    SaveLayout();
                    // A deliberate quit discards unsaved grades; only an unclean exit leaves a draft.
                    vm.ReactionsVM.DiscardDraft();
                    _housekeeping.Stop();
                    InputManager.Current.PreProcessInput -= OnPreProcessInput;
                    HelpService.Close();
                    vm.Dispose();
                }
            };
        }

        // async void: a WPF event handler. An exception reaches the dispatcher's unhandled-exception handler.
        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (ViewModel.IsTrainingMode)
            {
                await TrainingWindowLoadedAsync();
                return;
            }
            // At startup, not in the constructor: selecting a tab starts its background refresh.
            if (ViewModel.Settings.Current.OpenHomeOnStartup)
                ViewModel.SelectedTabIndex = MainTabs.Home;
            else
                RestoreLastTab();
            AttachLayout();
            E2EWorkflowSeeder.RepairBlanketNegatives(ViewModel.Database);
            DemoDataSeeder.AnalyzeIfNeverAnalyzed(ViewModel.Database, ViewModel.Analyzer);
            ViewModel.PanelsVM.Refresh();
            await ViewModel.WorklistVM.RefreshAsync();
            AcknowledgeIntendedUseIfNeeded();
            OfferLabSetupIfNeeded();
            ViewModel.RefreshSession();
            if (ViewModel.SessionViewOnly)
                ViewModel.SetStatus(ViewModel.SessionText + ". Commands that change laboratory data are disabled.");
            if (!_launch.IsUiTest)
            {
                ViewModel.ReactionsVM.OfferDraftRecovery();
                _ = CheckForUpdatesAtStartupAsync();
            }
            _lastScheduledCheck = System.DateTime.Now;
            await RunScheduledChecksOnceAsync();
            _housekeeping.Start();
            ViewModel.NotifyCapacityIfNeeded();
            if (!ViewModel.IsDatabaseNearCapacity || _launch.IsUiTest) return;

            var cap = ViewModel.GetCapacityStatus();
            var result = MessageBox.Show(
                $"The database is {cap.PercentUsed:0}% of the configured maximum size " +
                $"({DatabaseCapacityStatus.FormatBytes(cap.FileBytes)} / {DatabaseCapacityStatus.FormatBytes(cap.MaxBytes)}).\n\n" +
                "Would you like to purge old specimen data?",
                "Database nearly full",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (result == MessageBoxResult.Yes)
                ShowPurgeDatabase();
        }

        private void ShowPurgeDatabase()
        {
            var dlg = new Views.Dialogs.PurgeDatabaseDialog(ViewModel.Database) { Owner = this };
            if (dlg.ShowDialog() != true) return;

            ViewModel.RefreshAll();
            var status = $"Purged {dlg.DeletedCount} specimen(s). Database is now {dlg.SizeAfterDisplay}.";
            if (!string.IsNullOrEmpty(dlg.ArchivePath))
                status += $" Archive: {dlg.ArchivePath}";
            ViewModel.SetStatus(status);
            ViewModel.NotifyCapacityIfNeeded();

            var archiveNote = string.IsNullOrEmpty(dlg.ArchivePath)
                ? ""
                : $"\n\nArchive saved to:\n{dlg.ArchivePath}";
            MessageBox.Show(
                $"Removed {dlg.DeletedCount} specimen(s).\nDatabase size is now {dlg.SizeAfterDisplay}.{archiveNote}",
                "Purge complete",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        private void ShowOpenArchive()
        {
            var dlg = new Views.Dialogs.RestoreArchiveDialog(ViewModel.Database) { Owner = this };
            if (dlg.ShowDialog() != true || dlg.RestoreResult == null) return;

            ViewModel.RefreshAll();
            var result = dlg.RestoreResult;
            var status =
                $"Restored {result.SpecimensRestored} specimen(s)" +
                (result.SpecimensSkipped > 0 ? $", skipped {result.SpecimensSkipped} already present" : "") +
                ".";
            ViewModel.SetStatus(status);
            ViewModel.NotifyCapacityIfNeeded();
            MessageBox.Show(
                status +
                (result.PanelsRestored > 0 ? $"\nAlso restored {result.PanelsRestored} panel(s)." : ""),
                "Restore complete",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        // async void: a WPF event handler. An exception reaches the dispatcher's unhandled-exception handler.
        private async void TabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.Source != MainTabControl) return;
            var header = (MainTabControl.SelectedItem as TabItem)?.Header as string;
            if (header == "Analysis")
                ViewModel.AnalysisVM.OnTabSelected();
            ViewModel.AnnounceScreen(header);
            OnMainTabChanged();
            if (header == "Worklist")
                await ViewModel.WorklistVM.RefreshAsync(); // announces the refreshed counts when it finishes
            else if (header == "Home" && IsLoaded) // before the window is shown, Loaded refreshes everything
                await ViewModel.WorklistVM.RefreshAsync(); // Home refreshes itself after the Worklist does
        }

        private void SaveCurrent()
        {
            switch ((MainTabControl.SelectedItem as TabItem)?.Header as string)
            {
                case "Panels": ViewModel.PanelsVM.SaveAllCells(); break;
                case "Reactions": ViewModel.ReactionsVM.SaveCommand.Execute(null); break;
                default: ViewModel.SetStatus("No save action for this tab."); break;
            }
        }

        private void NewItem()
        {
            switch ((MainTabControl.SelectedItem as TabItem)?.Header as string)
            {
                case "Specimens": ViewModel.SpecimensVM.AddCommand.Execute(null); break;
                case "Panels": ViewModel.PanelsVM.AddCommand.Execute(null); break;
                case "Rules": ViewModel.RulesVM.AddCommand.Execute(null); break;
                default: ViewModel.SetStatus("No new item action for this tab."); break;
            }
        }

        private void ShowSettings()
        {
            var dlg = new Views.Dialogs.SettingsDialog(ViewModel.Database) { Owner = this };
            var saved = dlg.ShowDialog() == true;
            ViewModel.RefreshSession(); // users and roles may have changed even when Preferences were cancelled
            if (saved)
            {
                ViewModel.SetStatus("Preferences saved.");
                ViewModel.NotifyCapacityIfNeeded();
            }
        }

        private void ShowShortcuts() => HelpService.Show(HelpCatalog.ShortcutsId);

        private void BuildHelpTopicsMenu()
        {
            HelpTopicsMenu.Items.Clear();
            foreach (var node in HelpCatalog.Tree())
                HelpTopicsMenu.Items.Add(CreateTopicMenu(node));
        }

        private static MenuItem CreateTopicMenu(HelpTopicNode node)
        {
            var item = new MenuItem { Header = node.Title.Replace("_", "__") };
            if (node.Children.Count == 0)
            {
                item.Command = HelpCommands.ShowTopic;
                item.CommandParameter = node.Id;
                return item;
            }

            item.Items.Add(new MenuItem
            {
                Header = node.Title.Replace("_", "__"),
                Command = HelpCommands.ShowTopic,
                CommandParameter = node.Id
            });
            foreach (var child in node.Children)
                item.Items.Add(CreateTopicMenu(child));
            return item;
        }

        private void LoadDemoData()
        {
            if (MessageBox.Show(
                    "This will add sample specimens, panels, and results if they are not already present.\n" +
                    "Existing data will not be removed. Continue?",
                    "Load Demo Data", MessageBoxButton.YesNo, MessageBoxImage.Question)
                != MessageBoxResult.Yes) return;

            try
            {
                ClinicalDataSeeder.SeedIfNeeded(ViewModel.Database, ViewModel.Analyzer);
                DemoDataSeeder.SeedIfNeeded(ViewModel.Database);
                DemoDataSeeder.AnalyzeIfNeverAnalyzed(ViewModel.Database, ViewModel.Analyzer);
                E2EWorkflowSeeder.SeedIfNeeded(ViewModel.Database, ViewModel.Analyzer);
                ViewModel.RefreshAll();
                ViewModel.SetStatus("Sample workload and demo scenarios loaded.");
                MessageBox.Show(
                    "Sample data loaded.\n\n" +
                    "• 10 clinical specimens (2026-001 … 2026-010) on 5 shared panels\n" +
                    "• Enzyme (ficin) and absorption runs mixed in\n" +
                    "• 11 DEMO- scenarios including warehouse antigens with ficin/DTT runs\n" +
                    "• E2E- workups for warm, cold, auto, exotic, and combination patterns",
                    "Done", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (System.Exception ex)
            {
                MessageBox.Show($"Failed to seed demo data:\n{ex.Message}",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ShowAuditLog()
        {
            var dlg = new Views.Dialogs.AuditLogDialog(ViewModel.Database) { Owner = this };
            dlg.ShowDialog();
        }

        private void ExportConfiguration()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export Lab Configuration",
                Filter = "HemoIQ configuration (*.json)|*.json",
                FileName = $"hemoiq-configuration-{System.DateTime.Now:yyyyMMdd}.json",
            };
            if (dlg.ShowDialog(this) != true) return;
            var rules = ViewModel.Database.GetAllRules();
            System.IO.File.WriteAllText(dlg.FileName, ConfigurationBundle.Export(rules, AppSettings.Current, System.DateTime.Now));
            ViewModel.SetStatus($"Lab configuration ({rules.Count} rule(s) and Preferences) exported to {System.IO.Path.GetFileName(dlg.FileName)}.");
        }

        private void ImportConfiguration()
        {
            var db = ViewModel.Database;
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Import Lab Configuration", Filter = "HemoIQ configuration (*.json)|*.json" };
            if (dlg.ShowDialog(this) != true) return;
            ConfigurationPreview preview;
            try
            {
                preview = ConfigurationBundle.Preview(System.IO.File.ReadAllText(dlg.FileName), db.GetAllRules(),
                    db.GetKnownAntigens(), AppSettings.Current);
            }
            catch (System.Exception ex) when (ex is System.ArgumentException or System.IO.IOException)
            {
                MessageBox.Show(ex.Message, "Configuration not imported", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var summary = ConfigurationBundle.Summarize(preview);
            if (preview.HasProblems)
            {
                MessageBox.Show("Nothing was changed: the file has refused entries, so it would not reproduce its configuration.\n\n" + summary,
                    "Configuration not imported", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var removeLocalOnly = false;
            if (preview.LocalOnlyRules.Count > 0)
            {
                var answer = MessageBox.Show(summary + $"\n\n{preview.LocalOnlyRules.Count} stored rule(s) are not in the file. " +
                        "Remove them so the rules match the file exactly?\n\nYes: remove them (audited). No: keep them.",
                    "Import Lab Configuration", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No);
                if (answer == MessageBoxResult.Cancel) return;
                removeLocalOnly = answer == MessageBoxResult.Yes;
            }
            if (!preview.HasChanges && !removeLocalOnly)
            {
                MessageBox.Show("Nothing to change.\n\n" + summary, "Import Lab Configuration", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(summary + "\n\nApply the rules and Preferences together now?", "Import Lab Configuration",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            ConfigurationImportResult result;
            try
            {
                result = ConfigurationBundle.Apply(db, AppSettings.Current, preview, removeLocalOnly, System.IO.Path.GetFileName(dlg.FileName));
            }
            catch (System.Exception ex) when (ex is System.ArgumentException or System.UnauthorizedAccessException)
            {
                MessageBox.Show("Nothing was changed.\n\n" + ex.Message, "Configuration not imported", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            SettingsService.Save();
            ViewModel.RulesVM.Refresh();
            ViewModel.WorklistVM.Refresh();
            ViewModel.SetStatus($"Lab configuration imported: {result.RulesAdded} rule(s) added, {result.RulesUpdated} updated, " +
                                $"{result.RulesRemoved} removed, {result.PreferencesChanged} Preference(s) changed. " +
                                "Open investigations analyzed before this change are listed on the Worklist as Stale analysis.");
        }

        private void AcknowledgeIntendedUseIfNeeded()
        {
            if (AppSettings.Current.IntendedUseAcknowledged || _launch.IsUiTest) return;
            MessageBox.Show(SoftwareIdentity.IntendedUse, "Intended use",
                MessageBoxButton.OK, MessageBoxImage.Information);
            AppSettings.Current.IntendedUseAcknowledged = true;
            SettingsService.Save();
        }

        // ── Scheduled checks (#48, #35) ─────────────────────────────────────

        private readonly System.Windows.Threading.DispatcherTimer _housekeeping =
            new() { Interval = System.TimeSpan.FromSeconds(15) };
        private System.DateTime _lastScheduledCheck = System.DateTime.MinValue;

        private bool _scheduledCheckRunning;
        private System.DateTime _lastInboundCheck = System.DateTime.MinValue;

        /// <summary>Runs the scheduled checks in the background, unless a run is still going.</summary>
        private async System.Threading.Tasks.Task RunScheduledChecksOnceAsync()
        {
            if (_scheduledCheckRunning) return;
            _scheduledCheckRunning = true;
            try
            {
                await ViewModel.RunScheduledChecksAsync();
            }
            finally
            {
                _scheduledCheckRunning = false;
            }
        }

        // async void: a timer event handler. An exception reaches the dispatcher's unhandled-exception handler.
        private async void OnHousekeepingTick(object? sender, System.EventArgs e)
        {
            var now = System.DateTime.Now;
            if (_lock.ShouldLock(now.ToUniversalTime(), AppSettings.Current.SessionLockMinutes))
                LockSession();
            if (!_lock.IsLocked)
                await ViewModel.PollExternalChangesAsync(now.ToUniversalTime());
            // Hourly, and as soon as the date changes, so a lot that expires overnight is flagged in the morning.
            if (!_lock.IsLocked && (now - _lastScheduledCheck >= System.TimeSpan.FromHours(1) || now.Date != _lastScheduledCheck.Date))
            {
                _lastScheduledCheck = now;
                await RunScheduledChecksOnceAsync();
            }
            // HL7 inbound (#26): the folder is checked every 30 seconds while the session is unlocked.
            if (!_lock.IsLocked && now - _lastInboundCheck >= System.TimeSpan.FromSeconds(30))
            {
                _lastInboundCheck = now;
                await ViewModel.ProcessInboundAsync();
            }
        }

        private async void AlertClick(object sender, RoutedEventArgs e)
        {
            ViewModel.SelectedTabIndex = MainTabs.Worklist;
            await ViewModel.WorklistVM.RefreshAsync();
        }

        private async System.Threading.Tasks.Task ShowConsistencyReportAsync()
        {
            var db = ViewModel.Database;
            ConsistencyReportResult result;
            using (ViewModel.BeginBusy("Running the data consistency check..."))
            {
                result = await System.Threading.Tasks.Task.Run(() =>
                {
                    var r = ConsistencyReport.Run(db, System.DateTime.Now);
                    ConsistencyReport.Record(db, r, scheduled: false);
                    return r;
                });
            }
            await ViewModel.WorklistVM.RefreshAsync();
            var box = new TextBox
            {
                Text = result.Text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"), Margin = new Thickness(8),
            };
            var save = new Button { Content = "Save…", Width = 80, Margin = new Thickness(0, 0, 8, 0) };
            var close = new Button { Content = "Close", Width = 80, IsCancel = true };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8) };
            buttons.Children.Add(save);
            buttons.Children.Add(close);
            var root = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            root.Children.Add(box);
            var window = new Window
            {
                Title = $"Data consistency report — {result.Findings.Count} finding(s)",
                Width = 720, Height = 520, Owner = this, Content = root,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            };
            save.Click += (_, _) =>
            {
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "Save data consistency report", Filter = "Text (*.txt)|*.txt",
                    FileName = $"hemoiq-consistency-{System.DateTime.Now:yyyyMMdd-HHmm}.txt",
                };
                if (dlg.ShowDialog(window) == true) System.IO.File.WriteAllText(dlg.FileName, result.Text);
            };
            window.ShowDialog();
        }

        // ── Security and records (#15, #17, #18, #19) ───────────────────────

        private async System.Threading.Tasks.Task VerifyAuditLogAsync()
        {
            var db = ViewModel.Database;
            AuditVerification result;
            using (ViewModel.BeginBusy("Verifying the audit log..."))
            {
                result = await System.Threading.Tasks.Task.Run(() =>
                {
                    var r = AuditChain.Verify(db);
                    AuditChain.Record(db, r);
                    return r;
                });
            }
            ViewModel.SetStatus(result.FullyVerified ? $"Audit log verified ({result.Entries} entries)." : "Audit log check FAILED. See the details.");
            MessageBox.Show(result.Summary + (result.FullyVerified
                    ? "\n\nThis check was recorded in the audit log."
                    : "\n\nThe audit log was changed outside HemoIQ. Do not rely on entries from this point until it is explained; " +
                      "compare with a backup and record what you find. This check was recorded in the audit log."),
                "Verify Audit Log", MessageBoxButton.OK, result.FullyVerified ? MessageBoxImage.Information : MessageBoxImage.Error);
        }

        // ── Keyed audit hash (#23) ───────────────────────────────────────────

        private void ExportAuditChainHead()
        {
            var save = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export audit chain head",
                Filter = "Audit chain head|*.json",
                DefaultExt = "json",
                FileName = $"hemoiq_audit_head_{System.DateTime.Now:yyyyMMdd_HHmm}.json",
            };
            if (save.ShowDialog(this) != true) return;
            try
            {
                var text = AuditChain.ExportHead(ViewModel.Database);
                System.IO.File.WriteAllText(save.FileName, text);
                ViewModel.SetStatus($"Audit chain head exported to {System.IO.Path.GetFileName(save.FileName)}.");
                MessageBox.Show("The audit chain head was saved. Keep it outside the database (print it, or send it to your quality unit): " +
                                "a later change to the audit log up to this entry can then be detected even if the whole chain was rebuilt.",
                    "Export Audit Chain Head", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (System.Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException or System.Data.Common.DbException)
            {
                MessageBox.Show(ex.Message, "Export Audit Chain Head", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void StartNewAuditKey()
        {
            var reason = new Views.Dialogs.ReasonDialog(
                "Start a new audit key. Entries from now on are signed with the new key; earlier ones still verify with theirs. " +
                "Enter the reason (for example: a workstation with the key was replaced).") { Owner = this };
            if (reason.ShowDialog() != true) return;
            try
            {
                var epoch = ViewModel.Database.StartNewAuditKey(reason.Reason);
                ViewModel.SetStatus($"New audit key {epoch.Fingerprint[..12]} in use from entry {epoch.FromAuditId}.");
            }
            catch (System.Exception ex) when (ex is System.UnauthorizedAccessException or System.InvalidOperationException
                                                  or System.IO.IOException or System.Security.Cryptography.CryptographicException)
            {
                MessageBox.Show(ex.Message, "Start New Audit Key", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        // ── In-app accounts (#24) ────────────────────────────────────────────

        private void SwitchUser()
        {
            var unsaved = ViewModel.ReactionsVM.UnsavedGradesDescription;
            if (unsaved != null && MessageBox.Show(unsaved + "\n\nSwitch user anyway? The unsaved grades are discarded.", "Switch User",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            ViewModel.Database.SignOut();
            ViewModel.RefreshSession();
            var dlg = new Views.Dialogs.SignInDialog(ViewModel.Database) { Owner = this };
            dlg.ShowDialog();
            ViewModel.RefreshAll();
            ViewModel.SetStatus(dlg.DialogResult == true ? $"Signed in as {ViewModel.Session.CurrentLogin}." : "No one is signed in: view only.");
        }

        private void ChangePassword()
        {
            var dlg = new Views.Dialogs.SignInDialog(ViewModel.Database, Views.Dialogs.SignInDialog.Mode.ChangePassword,
                ViewModel.Session.CurrentLogin) { Owner = this };
            if (dlg.ShowDialog() == true) ViewModel.SetStatus("Your HemoIQ password was changed.");
        }

        private async System.Threading.Tasks.Task BackUpNowAsync()
        {
            BackupResult result;
            try
            {
                result = await ViewModel.BackUpNowAsync();
            }
            catch (System.UnauthorizedAccessException ex)
            {
                MessageBox.Show(ex.Message, "Back Up Now", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            MessageBox.Show(result.Message + (result.FilePath == null ? "" : $"\n\n{result.FilePath}"), "Back Up Now",
                MessageBoxButton.OK, result.Success ? MessageBoxImage.Information : MessageBoxImage.Error);
        }

        private void ShowRolePermissions()
        {
            new Views.Dialogs.RolePermissionsDialog(ViewModel.Database) { Owner = this }.ShowDialog();
            ViewModel.RefreshSession(); // a changed matrix can change what this user may do
        }

        private void ExportDeidentified()
        {
            var dlg = new Views.Dialogs.DeidentifiedExportDialog(ViewModel.Database,
                ViewModel.SpecimensVM.SelectedSpecimen?.AccessionNumber) { Owner = this };
            if (dlg.ShowDialog() == true && dlg.Result is DeidExportResult r)
                ViewModel.SetStatus($"Exported {r.Cases} de-identified case(s) to {System.IO.Path.GetFileName(r.Path)}. Review free text before sharing.");
        }

        // ── Inactivity lock (#16) ────────────────────────────────────────────

        private readonly InactivityLock _lock = new(System.DateTime.UtcNow);

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool LockWorkStation();

        private void OnPreProcessInput(object sender, PreProcessInputEventArgs e)
        {
            if (e.StagingItem.Input is KeyboardEventArgs or MouseButtonEventArgs or MouseWheelEventArgs
                || (e.StagingItem.Input is MouseEventArgs && e.StagingItem.Input.RoutedEvent == Mouse.MouseMoveEvent))
                _lock.Activity(System.DateTime.UtcNow);
        }

        private void LockSession()
        {
            if (_lock.IsLocked) return;
            _lock.Lock();
            ClosePalette(restoreFocus: false);
            ViewModel.Notifications.IsOpen = false;
            var minutes = AppSettings.Current.SessionLockMinutes;
            var loc = HemoIQ.Localization.LocalizedStrings.Instance;
            LockMessage.Text = loc.Format(nameof(HemoIQ.Resources.Strings.Main_LockMessage), minutes) +
                               (AppSettings.Current.SessionLockLocksWindows
                                   ? HemoIQ.Resources.Strings.Main_LockWindowsToo
                                   : HemoIQ.Resources.Strings.Main_LockChooseUnlock);
            RootContent.Visibility = Visibility.Hidden; // hidden, not covered: screen readers cannot read it either
            LockOverlay.Visibility = Visibility.Visible;
            UnlockButton.Focus();
            AppLog.Info($"Session locked after {minutes} minute(s) of inactivity");
            if (AppSettings.Current.SessionLockLocksWindows && !LockWorkStation())
                AppLog.Info("LockWorkStation failed; HemoIQ lock screen shown only");
        }

        private void UnlockClick(object sender, RoutedEventArgs e)
        {
            // HemoIQ accounts (#24): unlocking needs the signed-in person's HemoIQ password.
            var db = ViewModel.Database;
            if (db.InAppAccountsEnabled && !string.IsNullOrEmpty(db.Session.CurrentLogin))
            {
                var check = new Views.Dialogs.SignInDialog(db, Views.Dialogs.SignInDialog.Mode.Verify, db.Session.CurrentLogin,
                    $"HemoIQ is locked. Enter the HemoIQ password for {db.Session.CurrentLogin} to unlock, or use File > Switch User after unlocking.")
                    { Owner = this, Title = "Unlock HemoIQ" };
                if (check.ShowDialog() != true) return;
            }
            _lock.Unlock(System.DateTime.UtcNow);
            LockOverlay.Visibility = Visibility.Collapsed;
            RootContent.Visibility = Visibility.Visible;
            ViewModel.RefreshSession();
            AppLog.Info("Session unlocked");
        }

        // ── Barcode scans and the Go to box (#32) ─────────────────────────────

        private readonly BarcodeScanBuffer _scan = new();

        /// <summary>
        /// A scan is listened for only when no text field or grid has focus, so scanning into a
        /// field (an accession box in a dialog) still works, and a scan can never enter reaction grades.
        /// </summary>
        private static bool FocusTakesText() =>
            Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase or PasswordBox or ComboBox
                or DataGrid or DataGridCell or DataGridRow;

        private void OnScanTextInput(object sender, TextCompositionEventArgs e)
        {
            if (_lock.IsLocked || FocusTakesText() || string.IsNullOrEmpty(e.Text)) { _scan.Reset(); return; }
            foreach (var c in e.Text) _scan.Feed(c, System.DateTime.UtcNow);
        }

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_lock.IsLocked)
            {
                // Only the lock screen's own button may be used; shortcuts (Ctrl+S, Ctrl+N) are blocked.
                if (Keyboard.Modifiers != ModifierKeys.None || Keyboard.FocusedElement != UnlockButton) e.Handled = true;
                return;
            }
            if (e.Key != Key.Enter || FocusTakesText()) return;
            var scanned = _scan.Enter(System.DateTime.UtcNow);
            if (scanned == null) return;
            e.Handled = true;
            ViewModel.GoTo(scanned);
        }

        private void GoToBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || string.IsNullOrWhiteSpace(GoToBox.Text)) return;
            e.Handled = true;
            var target = ViewModel.GoTo(GoToBox.Text);
            if (target.Kind != BarcodeTargetKind.None) ViewModel.GoToText = string.Empty;
            else GoToBox.SelectAll();
        }

        // ── Command palette (#33) ────────────────────────────────────────────

        /// <summary>The palette's commands: built once from the menus, tabs and help topics; recent specimens are re-read on each open.</summary>
        public CommandRegistry Palette { get; } = new();

        public const string RecentCategory = "Recent specimen";

        private IInputElement? _focusBeforePalette;

        /// <summary>Commands that need a permission beyond opening a dialog, so the palette can say why they are greyed out.</summary>
        private Permission? PermissionFor(ICommand command)
        {
            var vm = ViewModel;
            if (ReferenceEquals(command, vm.ShowPurgeDatabaseCommand)) return Permission.PurgeData;
            if (ReferenceEquals(command, vm.ImportConfigurationCommand)) return Permission.ConfigurePreferences;
            if (ReferenceEquals(command, vm.LoadDemoDataCommand)) return Permission.RecordResults;
            return null;
        }

        private static HemoIQ.Localization.LocalizedStrings Loc => HemoIQ.Localization.LocalizedStrings.Instance;

        private void BuildPaletteRegistry()
        {
            var vm = ViewModel;
            Palette.Clear();
            foreach (var item in MainMenu.Items.OfType<MenuItem>())
                AddMenuCommands(item, MenuText(item.Header));

            foreach (var (header, index) in MainTabControl.Items.OfType<TabItem>().Select((t, i) => (t.Header as string, i)))
            {
                if (header == null) continue;
                Palette.Add(new PaletteCommand(Loc.Format(nameof(Strings.Main_PaletteShowTab), header), Strings.Main_PaletteCategoryTab, () => vm.SelectedTabIndex = index,
                    keywords: [header, "tab", "screen", "open"]));
            }

            Palette.Add(new PaletteCommand(Strings.Main_PaletteNewSpecimen, Strings.Main_PaletteCategoryAction, vm.StartNewSpecimen, () => vm.Session.CanRecord,
                ["add", "accession", "investigation"], disabledReason: () => Strings.Main_PaletteViewOnlyReason));
            Palette.Add(new PaletteCommand(Strings.Main_PaletteImportPanel, Strings.Main_PaletteCategoryAction, vm.StartPanelImport, () => vm.Session.CanRecord,
                ["panel", "lot", "csv", "xlsx", "antigram", "import"], disabledReason: () => Strings.Main_PaletteViewOnlyReason));

            foreach (var topic in HelpCatalog.All)
            {
                var id = topic.Id;
                Palette.Add(new PaletteCommand(Loc.Format(nameof(Strings.Main_PaletteHelpTopic), topic.Title), Strings.Main_PaletteCategoryHelp, () => HelpService.Show(id),
                    keywords: ["help", "manual", id]));
            }

            // Type or paste an accession, panel lot or MRN: the Go to box's resolver decides what it is.
            Palette.AddProvider(query =>
            {
                if (query.Length < 2) return [];
                var target = BarcodeLookup.Resolve(vm.Database, query);
                if (target.Kind == BarcodeTargetKind.None) return [];
                return [(new PaletteCommand(Loc.Format(nameof(Strings.Main_PaletteGoTo), target.Description), Strings.Main_PaletteCategoryGoTo, () => vm.GoTo(query),
                    keywords: [query], shortcut: "Ctrl+G"), 1000)];
            });
        }

        private static string MenuText(object? header) =>
            (header as string ?? "").Replace("__", "\u0001").Replace("_", "").Replace("\u0001", "_").Replace("...", "…").Trim();

        private void AddMenuCommands(MenuItem item, string path)
        {
            if (item == HelpTopicsMenu) return; // help topics are added one by one
            if (MenuCommand(item) is ICommand command && !ReferenceEquals(command, ViewModel.ShowCommandPaletteCommand))
            {
                var parameter = item.CommandParameter;
                var permission = PermissionFor(command);
                var db = ViewModel.Database;
                Palette.Add(new PaletteCommand(path, Strings.Main_PaletteCategoryMenu, () => command.Execute(parameter),
                    () => command.CanExecute(parameter) && (permission is not Permission p || AccessControl.Can(db, p)),
                    keywords: path.Split('>', StringSplitOptions.TrimEntries),
                    shortcut: string.IsNullOrEmpty(item.InputGestureText) ? null : item.InputGestureText,
                    disabledReason: () => permission is Permission p && !AccessControl.Can(db, p)
                        ? Loc.Format(nameof(Strings.Main_PaletteNeedsPermission), AccessControl.Describe(p))
                        : Strings.Main_PaletteNotAvailable));
            }
            foreach (var child in item.Items.OfType<MenuItem>())
                AddMenuCommands(child, path + " > " + MenuText(child.Header));
        }

        /// <summary>
        /// The menu item's command. While the window is being built its Command binding may not have
        /// read the view model yet, so the bound property is read from the view model directly.
        /// </summary>
        private ICommand? MenuCommand(MenuItem item)
        {
            if (item.Command != null) return item.Command;
            var path = BindingOperations.GetBinding(item, MenuItem.CommandProperty)?.Path?.Path;
            return string.IsNullOrEmpty(path) ? null : typeof(MainViewModel).GetProperty(path)?.GetValue(ViewModel) as ICommand;
        }

        private void RefreshRecentPaletteEntries()
        {
            var vm = ViewModel;
            Palette.RemoveCategory(RecentCategory);
            List<string> recent;
            try { recent = vm.Database.GetRecentSpecimensForOperator(vm.Session.CurrentLogin, 10); }
            catch (System.Data.Common.DbException ex)
            {
                AppLog.Error("Recent specimens for the command palette could not be read", ex);
                return;
            }
            foreach (var accession in recent)
            {
                var a = accession;
                Palette.Add(new PaletteCommand($"Open specimen {a}", RecentCategory, () => vm.OpenSpecimen(a),
                    keywords: [a, "specimen", "recent"]));
            }
        }

        /// <summary>Opens the palette (Ctrl+K). Never while the inactivity lock is showing.</summary>
        public void OpenPalette()
        {
            if (_lock.IsLocked) return;
            if (PaletteOverlay.Visibility == Visibility.Visible)
            {
                ClosePalette();
                return;
            }
            _focusBeforePalette = Keyboard.FocusedElement;
            RefreshRecentPaletteEntries();
            PaletteBox.Text = string.Empty;
            UpdatePaletteResults();
            PaletteOverlay.Visibility = Visibility.Visible;
            PaletteBox.Focus();
        }

        public bool IsPaletteOpen => PaletteOverlay.Visibility == Visibility.Visible;

        public void ClosePalette(bool restoreFocus = true)
        {
            if (PaletteOverlay.Visibility != Visibility.Visible) return;
            PaletteOverlay.Visibility = Visibility.Collapsed;
            if (restoreFocus && _focusBeforePalette is IInputElement previous) Keyboard.Focus(previous);
            _focusBeforePalette = null;
        }

        /// <summary>Sets the palette query (as if typed) and lists the matches.</summary>
        public IReadOnlyList<PaletteMatch> SetPaletteQuery(string query)
        {
            PaletteBox.Text = query;
            UpdatePaletteResults();
            return PaletteList.Items.OfType<PaletteMatch>().ToList();
        }

        private void UpdatePaletteResults()
        {
            var matches = Palette.Search(PaletteBox.Text, max: 40);
            PaletteList.ItemsSource = matches;
            PaletteList.SelectedIndex = matches.Count > 0 ? 0 : -1;
        }

        /// <summary>Runs the selected match. A greyed-out command is not run; the status line says why.</summary>
        public void RunSelectedPaletteCommand()
        {
            if (PaletteList.SelectedItem is not PaletteMatch match) return;
            if (!match.Command.CanExecute())
            {
                ViewModel.SetStatus($"{match.Title}: {match.DisabledReason ?? "not available now"}.");
                return;
            }
            ClosePalette(restoreFocus: false);
            // After the overlay is gone, so a dialog the command opens gets the focus.
            Dispatcher.BeginInvoke(() => CommandRegistry.Run(match), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void PaletteBox_TextChanged(object sender, TextChangedEventArgs e) => UpdatePaletteResults();

        private void PaletteBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Escape:
                    ClosePalette();
                    e.Handled = true;
                    break;
                case Key.Enter:
                    RunSelectedPaletteCommand();
                    e.Handled = true;
                    break;
                case Key.Down:
                case Key.Up:
                    var count = PaletteList.Items.Count;
                    if (count == 0) break;
                    var next = PaletteList.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                    PaletteList.SelectedIndex = Math.Clamp(next, 0, count - 1);
                    PaletteList.ScrollIntoView(PaletteList.SelectedItem);
                    if (!PaletteBox.IsKeyboardFocused) PaletteBox.Focus();
                    e.Handled = true;
                    break;
            }
        }

        private void PaletteList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => RunSelectedPaletteCommand();

        private void PaletteBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => ClosePalette();

        // A click inside the panel must not reach the backdrop, which closes the palette.
        private void PalettePanel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

        private void ShowLisMessageLog()
        {
            var dlg = new Views.Dialogs.LisMessageLogDialog(ViewModel.Database, ViewModel.Settings) { Owner = this };
            dlg.ShowDialog();
        }

        /// <summary>The opt-in startup check: at most once a day, never blocks, failures only logged.</summary>
        private async Task CheckForUpdatesAtStartupAsync()
        {
            try
            {
                var result = await ViewModel.Updates.CheckAtStartupAsync();
                if (result.Outcome is Services.Updates.UpdateCheckOutcome.Disabled or Services.Updates.UpdateCheckOutcome.NotDue)
                    return;
                SettingsService.Save(); // records when the check ran
                ViewModel.NoteUpdateCheck(result);
                if (result.UpdateAvailable)
                    ViewModel.SetStatus($"HemoIQ {result.Manifest!.Version} is available. Help > Check for Updates shows the details.");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                AppLog.Error("Startup update check", ex);
            }
        }

        private async Task CheckForUpdatesAsync()
        {
            ViewModel.SetStatus("Checking for updates...");
            var result = await ViewModel.Updates.CheckAsync();
            ViewModel.NoteUpdateCheck(result);
            ViewModel.SetStatus(result.UpdateAvailable ? $"HemoIQ {result.Manifest!.Version} is available." : result.Message);
            MessageBox.Show(result.Message, "Check for Updates", MessageBoxButton.OK,
                result.Outcome == Services.Updates.UpdateCheckOutcome.Failed ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }

        private void ShowAbout()
        {
            MessageBox.Show(SoftwareIdentity.AboutText(), "About",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}

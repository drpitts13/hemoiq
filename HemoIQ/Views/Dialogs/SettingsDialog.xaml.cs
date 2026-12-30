using HemoIQ.Resources;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    public partial class SettingsDialog : Window
    {
        private readonly DatabaseService? _db;

        /// <summary>The settings file's content stamp when the dialog opened.</summary>
        private readonly string _openedStamp;

        public SettingsDialog(DatabaseService? db = null)
        {
            _db = db;
            _openedStamp = SettingsFileStamp.Of(SettingsService.DefaultPath);
            InitializeComponent();
            // Never taller than the screen's working area, so Save and Cancel stay reachable on small displays.
            MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 40);
            var s = AppSettings.Current;
            LabNameBox.Text = s.LabName;
            DepartmentBox.Text = s.Department;
            ThresholdBox.Text = s.ProbabilityThreshold.ToString("0.00", CultureInfo.InvariantCulture);
            IdRuleBox.ItemsSource = new[] { "1 + 1", "2 + 2", "3 + 3" };
            var idCount = s.IdentificationCellCount;
            if (idCount < 1 || idCount > 3) idCount = 3;
            IdRuleBox.SelectedItem = $"{idCount} + {idCount}";
            AcsRuleoutBox.Text = s.AcsRuleoutCount.ToString();
            AcsAntigensBox.Text = s.AcsAdditionalAntigens;
            SeparationBox.Text = s.SeparationCellCount.ToString();
            DefaultRuleoutBox.Text = s.DefaultMinRuleoutCount.ToString();
            DefaultTypeBox.ItemsSource = AntigenConstants.SpecimenTypes;
            DefaultTypeBox.SelectedItem = s.DefaultSpecimenType;
            if (DefaultTypeBox.SelectedItem == null) DefaultTypeBox.SelectedIndex = 0;
            DatingDaysBox.Text = s.DefaultSpecimenDatingDays.ToString();
            ExpiryDaysBox.Text = s.ExpirationWarningDays.ToString();
            TransfusionWindowBox.Text = s.RecentTransfusionWindowDays.ToString();
            MaxDbSizeBox.Text = s.MaxDatabaseSizeMb.ToString();
            InitialsBox.Text = s.DefaultIdentifiedBy;
            ShowInactiveCheck.IsChecked = s.ShowInactiveByDefault;
            HideRuledOutCheck.IsChecked = s.HideRuledOutAntigenColumns;
            RequireReviewCheck.IsChecked = s.RequireSupervisorReview;
            TurnaroundBox.Text = s.TurnaroundThresholdDays.ToString();
            DatingLookbackBox.Text = s.DatingTransfusionLookbackDays.ToString();
            RhigWindowBox.Text = s.RhigPassiveWindowDays.ToString();
            RequireGridReviewCheck.IsChecked = s.RequireGridReview;
            UntransfusedValidityBox.Text = s.UntransfusedSpecimenValidityDays.ToString(CultureInfo.InvariantCulture);
            CriticalCallLookbackBox.Text = s.CriticalCallLookbackDays.ToString(CultureInfo.InvariantCulture);
            EvanescentBox.Text = s.EvanescentAntibodies;
            SessionLockBox.Text = s.SessionLockMinutes.ToString();
            LiveRefreshBox.Text = s.LiveRefreshSeconds.ToString(CultureInfo.InvariantCulture);
            LikelihoodFpBox.Text = s.LikelihoodFalsePositivePercent.ToString();
            LikelihoodFnBox.Text = s.LikelihoodFalseNegativePercent.ToString();
            LikelihoodHetFnBox.Text = s.LikelihoodHeterozygousFalseNegativePercent.ToString();
            InterferenceColdCheck.IsChecked = s.InterferenceSetAsideCold;
            InterferenceHtlaCheck.IsChecked = s.InterferenceSetAsideHtla;
            InterferenceRouleauxCheck.IsChecked = s.InterferenceSetAsideRouleaux;
            InterferenceDttCheck.IsChecked = s.InterferenceDttScoring;
            InterferenceCd38BaselineCheck.IsChecked = s.InterferenceSetAsideAntiCd38Baseline;
            SolverRuledOutCheck.IsChecked = s.SolverConsidersRuledOut;
            SolverUnmaskingCheck.IsChecked = s.SolverStrengthUnmasking;
            SolverBoostBox.ItemsSource = new[] { 0, 1, 2 };
            SolverBoostBox.SelectedItem = Math.Clamp(s.SolverCombinationBoostGrades, 0, 2);
            SessionLockWindowsCheck.IsChecked = s.SessionLockLocksWindows;
            CriticalTitersBox.Text = s.CriticalTiters;
            FollowUpBelowBox.Text = s.PrenatalFollowUpBelowCritical;
            FollowUpAtBox.Text = s.PrenatalFollowUpAtCritical;
            ExtraPhasesBox.Text = s.ExtraPhases;
            RequireReauthCheck.IsChecked = s.RequireReauthentication;
            BackupIntervalBox.Text = s.BackupIntervalHours.ToString(CultureInfo.InvariantCulture);
            BackupKeepBox.Text = s.BackupKeepCount.ToString(CultureInfo.InvariantCulture);
            BackupFolderBox.Text = s.BackupFolder;
            BackupStatusText.Text = db == null ? "" : BackupService.Status(db, s, DateTime.UtcNow).Text;
            LisFolderBox.Text = s.LisOutboundFolder;
            LisSendAppBox.Text = s.LisSendingApplication;
            LisSendFacBox.Text = s.LisSendingFacility;
            LisRecvAppBox.Text = s.LisReceivingApplication;
            LisRecvFacBox.Text = s.LisReceivingFacility;
            LisProcessingBox.ItemsSource = new[] { "P", "T" };
            LisProcessingBox.SelectedItem = s.LisProcessingId == "T" ? "T" : "P";
            LisEncodingBox.ItemsSource = new[] { "UTF-8", "ASCII" };
            LisEncodingBox.SelectedItem = s.LisEncoding == "ASCII" ? "ASCII" : "UTF-8";
            UpdateCheckBox.IsChecked = s.CheckForUpdatesAtStartup;
            LisInboundFolderBox.Text = s.LisInboundFolder;
            LisFhirCheck.IsChecked = s.LisFhirExport;
            NightlyFolderBox.Text = s.NightlyExportFolder;
            NightlyHourBox.Text = s.NightlyExportHour.ToString(CultureInfo.InvariantCulture);
            DeidAllowListBox.Text = s.DeidAllowList;
            UpdateUrlBox.Text = s.UpdateManifestUrl;
            GradeScaleBox.Text = s.ReactionGradeScale;
            GradeSynonymsBox.Text = s.ReactionGradeSynonyms;
            MethodNamesBox.Text = s.MethodNames;
            // The stored values stay "3+3", "Fisher" and "Either"; the cell-count method shows as "N+N"
            // because the lab sets N (1 to 3) above.
            IdRuleModeBox.ItemsSource = new[]
            {
                new DisplayChoice(LabSettings.RuleModeCells, HemoIQ.Resources.Strings.Prefs_RuleModeCells),
                new DisplayChoice(LabSettings.RuleModeFisher, HemoIQ.Resources.Strings.Prefs_RuleModeFisher),
                new DisplayChoice(LabSettings.RuleModeEither, HemoIQ.Resources.Strings.Prefs_RuleModeEither),
            };
            IdRuleModeBox.SelectedValue = Array.IndexOf(LabSettings.IdentificationRuleModes, s.IdentificationRuleMode) >= 0
                ? s.IdentificationRuleMode : LabSettings.DefaultIdentificationRuleMode;
            RuleoutExcludedCellsBox.Text = s.RuleoutExcludedCellCount.ToString(CultureInfo.InvariantCulture);
            WeakBatchModeBox.ItemsSource = LabSettings.WeakBatchModes;
            WeakBatchModeBox.SelectedItem = Array.IndexOf(LabSettings.WeakBatchModes, s.WeakBatchMode) >= 0 ? s.WeakBatchMode : "Auto";
            WeakBatchHetFnBox.Text = s.WeakBatchHeterozygousFalseNegativePercent.ToString(CultureInfo.InvariantCulture);
            AntibodyPriorsBox.Text = s.AntibodyPriorOverrides;
            ReconsiderationRatioBox.Text = s.ReconsiderationLikelihoodRatio.ToString(CultureInfo.InvariantCulture);
            ReconsiderationSingleCellBox.Text = s.ReconsiderationSingleCellLikelihoodRatio.ToString(CultureInfo.InvariantCulture);
            SyncSuggestedChecks();
            OpenHomeCheck.IsChecked = s.OpenHomeOnStartup;
            LoadDisplayChoices(s);
            _template = CopyOf(s);
            ShowTemplateSummary();
        }

        // ── Display (#31 theme, #40 language): per workstation, not transferred, applied when saved ──

        private sealed record DisplayChoice(string Name, string Display);

        private void LoadDisplayChoices(LabSettings s)
        {
            ThemeBox.ItemsSource = new[]
            {
                new DisplayChoice(nameof(Themes.ThemeChoice.System), HemoIQ.Resources.Strings.Theme_System),
                new DisplayChoice(nameof(Themes.ThemeChoice.Light), HemoIQ.Resources.Strings.Theme_Light),
                new DisplayChoice(nameof(Themes.ThemeChoice.Dark), HemoIQ.Resources.Strings.Theme_Dark),
                new DisplayChoice(nameof(Themes.ThemeChoice.HighContrast), HemoIQ.Resources.Strings.Theme_HighContrast),
            };
            ThemeBox.SelectedValue = Themes.ThemeManager.Normalize(s.Theme);
            LanguageBox.ItemsSource = Localization.UiLanguages.All.Select(l => new DisplayChoice(l.Name, l.Display)).ToList();
            LanguageBox.SelectedValue = Localization.UiLanguages.Normalize(s.UiLanguage);
            TouchModeBox.IsChecked = s.TouchMode;
            LogLevelBox.ItemsSource = Services.Logging.LogLevelSwitch.Names;
            LogLevelBox.SelectedItem = Services.Logging.LogLevelSwitch.Normalize(s.LogLevel);
        }

        private void SaveDisplayChoices(LabSettings s)
        {
            s.Theme = Themes.ThemeManager.Normalize(ThemeBox.SelectedValue as string);
            s.UiLanguage = Localization.UiLanguages.Normalize(LanguageBox.SelectedValue as string);
            s.TouchMode = TouchModeBox.IsChecked == true;
            s.LogLevel = Services.Logging.LogLevelSwitch.Normalize(LogLevelBox.SelectedItem as string);
        }

        // ── Report template (#37): edited on a copy, saved and audited with the Preferences ──

        private LabSettings _template = new();

        private static LabSettings CopyOf(LabSettings s) =>
            JsonSerializer.Deserialize<LabSettings>(JsonSerializer.Serialize(s)) ?? new LabSettings();

        private void ShowTemplateSummary()
        {
            var printed = ReportTemplate.PrintedSections(_template).Count;
            ReportTemplateText.Text = Strings.Format(nameof(Strings.Prefs_Msg_Sections), ReportTemplate.Version(_template), printed, Enum.GetValues<ReportSection>().Length) +
                                      (string.IsNullOrWhiteSpace(_template.ReportLogoFile) ? "" : Strings.Prefs_Msg_Logo);
        }

        private void ReportTemplateClick(object sender, RoutedEventArgs e)
        {
            // The lab name and department typed here are part of the previewed header.
            var working = CopyOf(_template);
            working.LabName = string.IsNullOrWhiteSpace(LabNameBox.Text) ? working.LabName : LabNameBox.Text.Trim();
            working.Department = DepartmentBox.Text.Trim();
            var dlg = new ReportTemplateDialog(working) { Owner = this };
            if (dlg.ShowDialog() != true) return;
            _template = dlg.Result;
            ShowTemplateSummary();
        }

        /// <summary>Copies the report-template values of <paramref name="from"/> onto <paramref name="to"/>.</summary>
        public static void ApplyTemplate(LabSettings from, LabSettings to)
        {
            to.ReportAddress = from.ReportAddress;
            to.ReportAccreditation = from.ReportAccreditation;
            to.ReportPhone = from.ReportPhone;
            to.ReportFooter = from.ReportFooter;
            to.ReportSections = from.ReportSections;
            to.ReportLogoFile = from.ReportLogoFile;
        }

        /// <summary>The reaction-entry settings (grade scale, synonyms, method names), as audited.</summary>
        private static string EntrySettingsJson(LabSettings s) =>
            JsonSerializer.Serialize(new { s.ReactionGradeScale, s.ReactionGradeSynonyms, s.MethodNames });

        private bool _syncingPhases;

        private void ExtraPhasesBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (_syncingPhases) return;
            SyncSuggestedChecks();
        }

        private void SuggestedPhaseChanged(object sender, RoutedEventArgs e)
        {
            if (_syncingPhases) return;
            _syncingPhases = true;
            ExtraPhasesBox.Text = ExtraPhaseParser.FromSuggested(
                PhaseRtCheck.IsChecked == true,
                PhasePegCheck.IsChecked == true,
                PhaseGelCheck.IsChecked == true,
                PhaseSolidCheck.IsChecked == true,
                ExtraPhasesBox.Text,
                PhaseTiterGridCheck.IsChecked == true);
            _syncingPhases = false;
        }

        private void SyncSuggestedChecks()
        {
            if (PhaseRtCheck == null || PhaseTiterGridCheck == null) return;
            _syncingPhases = true;
            PhaseRtCheck.IsChecked = ExtraPhaseParser.Contains(ExtraPhasesBox.Text, "RT");
            PhasePegCheck.IsChecked = ExtraPhaseParser.Contains(ExtraPhasesBox.Text, "PEG");
            PhaseGelCheck.IsChecked = ExtraPhaseParser.Contains(ExtraPhasesBox.Text, "Gel");
            PhaseSolidCheck.IsChecked = ExtraPhaseParser.Contains(ExtraPhasesBox.Text, "Solid");
            PhaseTiterGridCheck.IsChecked = ExtraPhaseParser.ContainsTiterGrid(ExtraPhasesBox.Text);
            _syncingPhases = false;
        }

        private void ExportClick(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = Strings.Prefs_Msg_ExportPreferences,
                Filter = "HemoIQ Preferences (*.json)|*.json",
                FileName = $"hemoiq-preferences-{DateTime.Now:yyyyMMdd}.json",
            };
            if (dlg.ShowDialog(this) != true) return;
            System.IO.File.WriteAllText(dlg.FileName, PreferenceTransfer.Export(AppSettings.Current, DateTime.Now));
            MessageBox.Show(Strings.Prefs_Msg_PreferencesLastSavedWereExportedUnsaved,
                Strings.Prefs_Msg_ExportPreferences, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void ImportClick(object sender, RoutedEventArgs e)
        {
            if (_db == null) return;
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = Strings.Prefs_Msg_ImportPreferences, Filter = "HemoIQ Preferences (*.json)|*.json" };
            if (dlg.ShowDialog(this) != true) return;
            PreferencePreview preview;
            try
            {
                preview = PreferenceTransfer.Preview(System.IO.File.ReadAllText(dlg.FileName), AppSettings.Current);
                PreferenceTransfer.CheckGradesInUse(preview, AppSettings.Current, _db.GetGradesInUse());
            }
            catch (Exception ex) when (ex is ArgumentException or System.IO.IOException)
            {
                MessageBox.Show(ex.Message, Strings.Prefs_Msg_PreferencesNotImported, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var summary = PreferenceTransfer.Summarize(preview);
            if (preview.Changes.Count == 0)
            {
                MessageBox.Show(Strings.Prefs_Msg_NothingChange + summary, Strings.Prefs_Msg_ImportPreferences, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(summary + Strings.Prefs_Msg_RefusedValuesSkippedApplyTheseChanges,
                    Strings.Prefs_Msg_ImportPreferences, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try
            {
                PreferenceTransfer.Apply(_db, AppSettings.Current, preview, System.IO.Path.GetFileName(dlg.FileName));
            }
            catch (UnauthorizedAccessException ex)
            {
                MessageBox.Show(ex.Message, Strings.Prefs_Msg_Preferences, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            SettingsService.Save();
            DialogResult = true;
        }

        private static string InterfaceSnapshot(LabSettings s) => JsonSerializer.Serialize(new
        {
            s.LisOutboundFolder, s.LisSendingApplication, s.LisSendingFacility, s.LisReceivingApplication,
            s.LisReceivingFacility, s.LisProcessingId, s.LisEncoding, s.CheckForUpdatesAtStartup, s.UpdateManifestUrl,
            s.LisInboundFolder, s.LisFhirExport, s.NightlyExportFolder, s.NightlyExportHour, s.DeidAllowList,
        });

        private void UsersClick(object sender, RoutedEventArgs e)
        {
            if (_db == null) return;
            new UsersDialog(_db) { Owner = this }.ShowDialog();
        }

        private void SaveClick(object sender, RoutedEventArgs e)
        {
            if (_db != null && !AccessControl.Can(_db, Permission.ConfigurePreferences))
            {
                try { AccessControl.Demand(_db, Permission.ConfigurePreferences); }
                catch (UnauthorizedAccessException ex)
                {
                    MessageBox.Show(ex.Message, Strings.Prefs_Msg_Preferences, MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }
            if (!LabSettings.TryParseDecimal(ThresholdBox.Text, out var threshold) ||
                threshold < 0.3 || threshold > 0.95)
            {
                MessageBox.Show(Strings.Prefs_Msg_ScoreThresholdMustNumberBetween0,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                ThresholdBox.Focus();
                return;
            }
            if (!int.TryParse(SeparationBox.Text.Trim(), out var separationCount) ||
                separationCount < 0 || separationCount > 5)
            {
                MessageBox.Show(Strings.Prefs_Msg_MultipleAbSeparationMustNumberBetween,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                SeparationBox.Focus();
                return;
            }
            if (!int.TryParse(AcsRuleoutBox.Text.Trim(), out var acsCount) || acsCount < 1 || acsCount > 5)
            {
                MessageBox.Show(Strings.Prefs_Msg_ACSRuleOutsMustNumberBetween,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                AcsRuleoutBox.Focus();
                return;
            }
            if (!AntigenConstants.TryParseAcsAdditions(AcsAntigensBox.Text, out var acsAdditions, out var acsProblem))
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Prefs_Msg_ACSAntigensAdded), acsProblem), Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                AcsAntigensBox.Focus();
                return;
            }
            if (!int.TryParse(DefaultRuleoutBox.Text.Trim(), out var defaultRuleouts) ||
                defaultRuleouts < 1 || defaultRuleouts > 5)
            {
                MessageBox.Show(Strings.Prefs_Msg_DefaultRuleOutsMustNumberBetween,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                DefaultRuleoutBox.Focus();
                return;
            }
            if (!int.TryParse(DatingDaysBox.Text.Trim(), out var datingDays) || datingDays < 0 || datingDays > 14)
            {
                MessageBox.Show(Strings.Prefs_Msg_SpecimenDatingDaysMustBetween0,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                DatingDaysBox.Focus();
                return;
            }
            if (!int.TryParse(ExpiryDaysBox.Text.Trim(), out var days) || days < 1 || days > 90)
            {
                MessageBox.Show(Strings.Prefs_Msg_ExpirationWarningDaysMustBetween1,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                ExpiryDaysBox.Focus();
                return;
            }
            if (!int.TryParse(TransfusionWindowBox.Text.Trim(), out var transfusionDays) ||
                transfusionDays < 1 || transfusionDays > 365)
            {
                MessageBox.Show(Strings.Prefs_Msg_RecentTransfusionWindowMustBetween1,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                TransfusionWindowBox.Focus();
                return;
            }
            if (!int.TryParse(TurnaroundBox.Text.Trim(), out var turnaroundDays) ||
                turnaroundDays < 1 || turnaroundDays > 60)
            {
                MessageBox.Show(Strings.Prefs_Msg_TurnaroundThresholdMustBetween160,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                TurnaroundBox.Focus();
                return;
            }
            if (!int.TryParse(DatingLookbackBox.Text.Trim(), out var lookback) || lookback < 1 || lookback > 365)
            {
                MessageBox.Show(Strings.Prefs_Msg_DatingLookBackMustBetween1,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                DatingLookbackBox.Focus();
                return;
            }
            if (!int.TryParse(RhigWindowBox.Text.Trim(), out var rhigDays) || rhigDays < 1 || rhigDays > 365)
            {
                MessageBox.Show(Strings.Prefs_Msg_RhIGPassiveWindowMustBetween1,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                RhigWindowBox.Focus();
                return;
            }
            if (!int.TryParse(UntransfusedValidityBox.Text.Trim(), out var untransfusedDays) || untransfusedDays < 0 ||
                untransfusedDays > LabSettings.MaxSpecimenValidityDays)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Prefs_Msg_UntransfusedSpecimenValidityMustBetween0), LabSettings.MaxSpecimenValidityDays),
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                UntransfusedValidityBox.Focus();
                return;
            }
            if (!int.TryParse(CriticalCallLookbackBox.Text.Trim(), out var callDays) || callDays < 0 ||
                callDays > LabSettings.MaxCriticalCallLookbackDays)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Prefs_Msg_CriticalCallLookBackMustBetween), LabSettings.MaxCriticalCallLookbackDays),
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                CriticalCallLookbackBox.Focus();
                return;
            }
            if (LabSettings.EvanescentProblem(EvanescentBox.Text) is string evanescentProblem)
            {
                MessageBox.Show(Strings.Prefs_Msg_EvanescentAntibodies + evanescentProblem + ".",
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                EvanescentBox.Focus();
                return;
            }
            if (!int.TryParse(SessionLockBox.Text.Trim(), out var lockMinutes) || lockMinutes < 0 ||
                lockMinutes > InactivityLock.MaxMinutes)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Prefs_Msg_LockAfterIdleMustBetween0), InactivityLock.MaxMinutes),
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                SessionLockBox.Focus();
                return;
            }
            if (!int.TryParse(LiveRefreshBox.Text.Trim(), out var liveRefresh) || liveRefresh < 0 ||
                liveRefresh > LiveRefresh.MaxSeconds || (liveRefresh > 0 && liveRefresh < LiveRefresh.MinSeconds))
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Prefs_Msg_LiveRefreshMust0OffBetween), LiveRefresh.MinSeconds, LiveRefresh.MaxSeconds),
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                LiveRefreshBox.Focus();
                return;
            }
            if (!int.TryParse(MaxDbSizeBox.Text.Trim(), out var maxMb) || maxMb < 50 || maxMb > 10240)
            {
                MessageBox.Show(Strings.Prefs_Msg_MaximumDatabaseSizeMustBetween50,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                MaxDbSizeBox.Focus();
                return;
            }
            if (!int.TryParse(BackupIntervalBox.Text.Trim(), out var backupHours) || backupHours < 0 ||
                backupHours > LabSettings.MaxBackupIntervalHours)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Prefs_Msg_BackUpEveryMustBetween0), LabSettings.MaxBackupIntervalHours),
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                BackupIntervalBox.Focus();
                return;
            }
            if (!int.TryParse(BackupKeepBox.Text.Trim(), out var backupKeep) || backupKeep < 1 ||
                backupKeep > LabSettings.MaxBackupKeepCount)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Prefs_Msg_BackupsKeepMustBetween1), LabSettings.MaxBackupKeepCount),
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                BackupKeepBox.Focus();
                return;
            }
            var backupFolder = BackupFolderBox.Text.Trim();
            if (backupFolder.Length > 0 && (!System.IO.Path.IsPathFullyQualified(backupFolder) ||
                                            backupFolder.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0))
            {
                MessageBox.Show(Strings.Prefs_Msg_BackupFolderMustFullPathSuch,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                BackupFolderBox.Focus();
                return;
            }
            var requireReauth = RequireReauthCheck.IsChecked == true;
            var reauthChanged = requireReauth != AppSettings.Current.RequireReauthentication;
            if (reauthChanged && _db != null && !AccessControl.IsAdministrator(_db))
            {
                MessageBox.Show(Strings.Prefs_Msg_OnlyAdministratorCanChangeWhetherWindows,
                    Strings.Prefs_Msg_Preferences, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var lisFolder = LisFolderBox.Text.Trim();
            if (lisFolder.Length > 0 && lisFolder != AppSettings.Current.LisOutboundFolder && !System.IO.Directory.Exists(lisFolder))
            {
                MessageBox.Show(Strings.Prefs_Msg_HL7OutboundFolderDoesNotExist,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                LisFolderBox.Focus();
                return;
            }
            foreach (var box in new[] { LisSendAppBox, LisSendFacBox, LisRecvAppBox, LisRecvFacBox })
            {
                if (Services.Lis.Hl7Settings.CleanName(box.Text, "") == box.Text.Trim()) continue;
                MessageBox.Show(Strings.Prefs_Msg_HL7ApplicationFacilityNamesCannotContain,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                box.Focus();
                return;
            }
            var inboundFolder = LisInboundFolderBox.Text.Trim();
            var nightlyFolder = NightlyFolderBox.Text.Trim();
            foreach (var (folderText, box, what) in new[]
                     {
                         (inboundFolder, LisInboundFolderBox, Strings.Prefs_Msg_HL7InboundFolder),
                         (nightlyFolder, NightlyFolderBox, Strings.Prefs_Msg_NightlyExportFolder),
                     })
            {
                if (folderText.Length == 0 || System.IO.Directory.Exists(folderText)) continue;
                MessageBox.Show(Strings.Format(nameof(Strings.Prefs_Msg_DoesNotExistCannotReachedCreate), what),
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                box.Focus();
                return;
            }
            if (!int.TryParse(NightlyHourBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var nightlyHour) || nightlyHour > 23)
            {
                MessageBox.Show(Strings.Prefs_Msg_NightlyExportHourMustWholeNumber,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                NightlyHourBox.Focus();
                return;
            }
            var updateUrl = UpdateUrlBox.Text.Trim();
            if (!Services.Updates.UpdateCheckService.IsAcceptableManifestUrl(updateUrl))
            {
                MessageBox.Show(Strings.Prefs_Msg_UpdateManifestURLMustHttpsAddress,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                UpdateUrlBox.Focus();
                return;
            }
            var interfaceBefore = InterfaceSnapshot(AppSettings.Current);

            if (!Services.CriticalTiterTable.TryParse(CriticalTitersBox.Text, out var criticalTiters, out var titerProblem))
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Prefs_Msg_CriticalTiters), titerProblem), Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                CriticalTitersBox.Focus();
                return;
            }
            var followBelow = FollowUpBelowBox.Text.Trim();
            var followAt = FollowUpAtBox.Text.Trim();
            if (followBelow.Length > LabSettings.MaxFollowUpLength || followAt.Length > LabSettings.MaxFollowUpLength)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Prefs_Msg_EachPrenatalFollowUpNoteCan), LabSettings.MaxFollowUpLength),
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var gradeScaleText = GradeScaleBox.Text.Trim();
            var synonymsText = GradeSynonymsBox.Text.Trim();
            if (!GradeScale.TryCreate(gradeScaleText, synonymsText, _db?.GetGradesInUse(), out var scale, out var scaleProblems))
            {
                MessageBox.Show(Strings.Prefs_Msg_GradeScaleSynonyms + string.Join("\n", scaleProblems),
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                GradeScaleBox.Focus();
                return;
            }
            if (!MethodNames.TryCreate(MethodNamesBox.Text, out var methodNames, out var methodProblems))
            {
                MessageBox.Show(Strings.Prefs_Msg_MethodNames + string.Join("\n", methodProblems),
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                MethodNamesBox.Focus();
                return;
            }

            // Optimistic concurrency for the settings file (#22): another HemoIQ window (or an import)
            // that saved Preferences while this dialog was open is never silently overwritten.
            if (!string.Equals(SettingsFileStamp.Of(SettingsService.DefaultPath), _openedStamp, StringComparison.Ordinal))
            {
                MessageBox.Show(SettingsFileStamp.ConflictMessage, Strings.Prefs_Msg_Preferences, MessageBoxButton.OK, MessageBoxImage.Warning);
                SettingsService.Load();
                DialogResult = false;
                return;
            }
            var entryBefore = EntrySettingsJson(AppSettings.Current);
            AppSettings.Current.ReactionGradeScale = string.IsNullOrWhiteSpace(gradeScaleText) ? "" : GradeScale.FormatGrades(scale.Grades);
            AppSettings.Current.ReactionGradeSynonyms = GradeScale.FormatSynonyms(scale.Synonyms);
            AppSettings.Current.MethodNames = MethodNames.Format(methodNames.ByKey);
            var entryAfter = EntrySettingsJson(AppSettings.Current);

            if (!int.TryParse(LikelihoodFpBox.Text.Trim(), out var lrFp) || lrFp < 1 || lrFp > 20 ||
                !int.TryParse(LikelihoodFnBox.Text.Trim(), out var lrFn) || lrFn < 1 || lrFn > 30 ||
                !int.TryParse(LikelihoodHetFnBox.Text.Trim(), out var lrHet) || lrHet < 1 || lrHet > 50)
            {
                MessageBox.Show(Strings.Prefs_Msg_LikelihoodErrorsMustWholePercentagesFalse,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                LikelihoodFpBox.Focus();
                return;
            }

            if (!int.TryParse(RuleoutExcludedCellsBox.Text.Trim(), out var excludedCells) || excludedCells < 1 || excludedCells > 5)
            {
                MessageBox.Show(Strings.Prefs_Msg_RuleoutExcludedCellsMustBetween,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                RuleoutExcludedCellsBox.Focus();
                return;
            }
            if (!int.TryParse(WeakBatchHetFnBox.Text.Trim(), out var weakHetFn) || weakHetFn < 1 || weakHetFn > 80)
            {
                MessageBox.Show(Strings.Prefs_Msg_WeakBatchHetFnMustBetween,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                WeakBatchHetFnBox.Focus();
                return;
            }
            if (!int.TryParse(ReconsiderationRatioBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var reconsiderRatio)
                || reconsiderRatio < 0 || reconsiderRatio == 1 || reconsiderRatio > LabSettings.MaxReconsiderationLikelihoodRatio)
            {
                MessageBox.Show(Strings.Prefs_Msg_ReconsiderationMustBetween,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                ReconsiderationRatioBox.Focus();
                return;
            }
            if (!int.TryParse(ReconsiderationSingleCellBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var reconsiderSingle)
                || reconsiderSingle < 0 || reconsiderSingle == 1 || reconsiderSingle > LabSettings.MaxReconsiderationLikelihoodRatio)
            {
                MessageBox.Show(Strings.Prefs_Msg_ReconsiderationSingleCellMustBetween,
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                ReconsiderationSingleCellBox.Focus();
                return;
            }
            if (!Services.Analysis.AntibodyPrevalenceModel.TryParseOverrides(AntibodyPriorsBox.Text, out var priorOverrides, out var priorProblem))
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Prefs_Msg_AntibodyPriors), priorProblem),
                    Strings.Prefs_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                AntibodyPriorsBox.Focus();
                return;
            }
            // Round 3 evidence settings: they change verdicts or the evidence, so they are audited as
            // update_settings (which marks open analyses stale) and recorded with every analysis.
            var evidenceBefore = EvidenceSettingsJson(AppSettings.Current);
            AppSettings.Current.IdentificationRuleMode = IdRuleModeBox.SelectedValue as string ?? LabSettings.DefaultIdentificationRuleMode;
            AppSettings.Current.RuleoutExcludedCellCount = excludedCells;
            AppSettings.Current.WeakBatchMode = WeakBatchModeBox.SelectedItem as string ?? "Auto";
            AppSettings.Current.WeakBatchHeterozygousFalseNegativePercent = weakHetFn;
            AppSettings.Current.AntibodyPriorOverrides = Services.Analysis.AntibodyPrevalenceModel.Format(priorOverrides);
            AppSettings.Current.ReconsiderationLikelihoodRatio = reconsiderRatio;
            AppSettings.Current.ReconsiderationSingleCellLikelihoodRatio = reconsiderSingle;
            var evidenceAfter = EvidenceSettingsJson(AppSettings.Current);

            var before = JsonSerializer.Serialize(AppSettings.Current.ClinicalSnapshot());
            var templateBefore = ReportTemplate.SnapshotJson(AppSettings.Current);
            var titerBefore = JsonSerializer.Serialize(new { AppSettings.Current.CriticalTiters,
                AppSettings.Current.PrenatalFollowUpBelowCritical, AppSettings.Current.PrenatalFollowUpAtCritical });
            AppSettings.Current.CriticalTiters = criticalTiters.Format();
            AppSettings.Current.PrenatalFollowUpBelowCritical = followBelow.Length == 0 ? LabSettings.DefaultPrenatalFollowUpBelowCritical : followBelow;
            AppSettings.Current.PrenatalFollowUpAtCritical = followAt.Length == 0 ? LabSettings.DefaultPrenatalFollowUpAtCritical : followAt;
            var titerAfter = JsonSerializer.Serialize(new { AppSettings.Current.CriticalTiters,
                AppSettings.Current.PrenatalFollowUpBelowCritical, AppSettings.Current.PrenatalFollowUpAtCritical });
            AppSettings.Current.LabName = LabNameBox.Text.Trim();
            AppSettings.Current.Department = DepartmentBox.Text.Trim();
            AppSettings.Current.ProbabilityThreshold = threshold;
            var idRule = IdRuleBox.SelectedItem?.ToString() ?? "3 + 3";
            AppSettings.Current.IdentificationCellCount =
                idRule.StartsWith("1") ? 1 : idRule.StartsWith("2") ? 2 : 3;
            AppSettings.Current.AcsRuleoutCount = acsCount;
            AppSettings.Current.AcsAdditionalAntigens = acsAdditions;
            AppSettings.Current.SeparationCellCount = separationCount;
            AppSettings.Current.DefaultMinRuleoutCount = defaultRuleouts;
            AppSettings.Current.DefaultSpecimenType = DefaultTypeBox.SelectedItem?.ToString() ?? "serum";
            AppSettings.Current.DefaultSpecimenDatingDays = datingDays;
            AppSettings.Current.ExpirationWarningDays = days;
            AppSettings.Current.RecentTransfusionWindowDays = transfusionDays;
            AppSettings.Current.MaxDatabaseSizeMb = maxMb;
            AppSettings.Current.DefaultIdentifiedBy = LabSettings.NormalizeInitials(InitialsBox.Text);
            AppSettings.Current.ShowInactiveByDefault = ShowInactiveCheck.IsChecked == true;
            AppSettings.Current.HideRuledOutAntigenColumns = HideRuledOutCheck.IsChecked == true;
            AppSettings.Current.RequireSupervisorReview = RequireReviewCheck.IsChecked == true;
            AppSettings.Current.TurnaroundThresholdDays = turnaroundDays;
            AppSettings.Current.DatingTransfusionLookbackDays = lookback;
            AppSettings.Current.RhigPassiveWindowDays = rhigDays;
            AppSettings.Current.RequireGridReview = RequireGridReviewCheck.IsChecked == true;
            AppSettings.Current.InterferenceSetAsideCold = InterferenceColdCheck.IsChecked == true;
            AppSettings.Current.InterferenceSetAsideHtla = InterferenceHtlaCheck.IsChecked == true;
            AppSettings.Current.InterferenceSetAsideRouleaux = InterferenceRouleauxCheck.IsChecked == true;
            AppSettings.Current.InterferenceDttScoring = InterferenceDttCheck.IsChecked == true;
            AppSettings.Current.InterferenceSetAsideAntiCd38Baseline = InterferenceCd38BaselineCheck.IsChecked == true;
            AppSettings.Current.SolverConsidersRuledOut = SolverRuledOutCheck.IsChecked == true;
            AppSettings.Current.SolverStrengthUnmasking = SolverUnmaskingCheck.IsChecked == true;
            AppSettings.Current.SolverCombinationBoostGrades = SolverBoostBox.SelectedItem is int boost ? boost : 0;
            AppSettings.Current.UntransfusedSpecimenValidityDays = untransfusedDays;
            AppSettings.Current.CriticalCallLookbackDays = callDays;
            AppSettings.Current.EvanescentAntibodies = LabSettings.NormalizeEvanescent(EvanescentBox.Text);
            AppSettings.Current.ExtraPhases = ExtraPhasesBox.Text;
            var lockWindows = SessionLockWindowsCheck.IsChecked == true;
            var lockChanged = AppSettings.Current.SessionLockMinutes != lockMinutes ||
                              AppSettings.Current.SessionLockLocksWindows != lockWindows;
            var lockBefore = JsonSerializer.Serialize(new { AppSettings.Current.SessionLockMinutes, AppSettings.Current.SessionLockLocksWindows });
            ApplyTemplate(_template, AppSettings.Current);
            AppSettings.Current.OpenHomeOnStartup = OpenHomeCheck.IsChecked == true;
            SaveDisplayChoices(AppSettings.Current);
            AppSettings.Current.SessionLockMinutes = lockMinutes;
            AppSettings.Current.LiveRefreshSeconds = liveRefresh;
            AppSettings.Current.SessionLockLocksWindows = lockWindows;
            var backupBefore = JsonSerializer.Serialize(new { AppSettings.Current.BackupIntervalHours, AppSettings.Current.BackupKeepCount, AppSettings.Current.BackupFolder });
            AppSettings.Current.RequireReauthentication = requireReauth;
            AppSettings.Current.BackupIntervalHours = backupHours;
            AppSettings.Current.BackupKeepCount = backupKeep;
            AppSettings.Current.BackupFolder = backupFolder;
            var backupAfter = JsonSerializer.Serialize(new { AppSettings.Current.BackupIntervalHours, AppSettings.Current.BackupKeepCount, AppSettings.Current.BackupFolder });
            AppSettings.Current.LisOutboundFolder = lisFolder;
            AppSettings.Current.LisSendingApplication = Services.Lis.Hl7Settings.CleanName(LisSendAppBox.Text, "HemoIQ");
            AppSettings.Current.LisSendingFacility = LisSendFacBox.Text.Trim();
            AppSettings.Current.LisReceivingApplication = LisRecvAppBox.Text.Trim();
            AppSettings.Current.LisReceivingFacility = LisRecvFacBox.Text.Trim();
            AppSettings.Current.LisProcessingId = LisProcessingBox.SelectedItem as string ?? "P";
            AppSettings.Current.LisEncoding = LisEncodingBox.SelectedItem as string ?? "UTF-8";
            AppSettings.Current.CheckForUpdatesAtStartup = UpdateCheckBox.IsChecked == true;
            AppSettings.Current.UpdateManifestUrl = updateUrl;
            AppSettings.Current.LisInboundFolder = inboundFolder;
            AppSettings.Current.LisFhirExport = LisFhirCheck.IsChecked == true;
            AppSettings.Current.NightlyExportFolder = nightlyFolder;
            AppSettings.Current.NightlyExportHour = nightlyHour;
            AppSettings.Current.DeidAllowList = DeidAllowListBox.Text.Trim();
            var interfaceAfter = InterfaceSnapshot(AppSettings.Current);
            SettingsService.Save();
            // Security safeguards: changing them is audited even though they do not affect analysis.
            if (_db != null && reauthChanged)
                _db.AppendAudit("update_reauthentication", "settings", "lab", null,
                    JsonSerializer.Serialize(new { RequireReauthentication = !requireReauth }),
                    JsonSerializer.Serialize(new { RequireReauthentication = requireReauth }));
            if (_db != null && backupBefore != backupAfter)
                _db.AppendAudit("update_backup_settings", "settings", "lab", null, backupBefore, backupAfter);
            // Where results are sent, and where the software looks for updates, are audited.
            if (_db != null && interfaceBefore != interfaceAfter)
                _db.AppendAudit("update_interface_settings", "settings", "lab", null, interfaceBefore, interfaceAfter);
            var lrBefore = JsonSerializer.Serialize(new
            {
                AppSettings.Current.LikelihoodFalsePositivePercent,
                AppSettings.Current.LikelihoodFalseNegativePercent,
                AppSettings.Current.LikelihoodHeterozygousFalseNegativePercent,
            });
            AppSettings.Current.LikelihoodFalsePositivePercent = lrFp;
            AppSettings.Current.LikelihoodFalseNegativePercent = lrFn;
            AppSettings.Current.LikelihoodHeterozygousFalseNegativePercent = lrHet;
            var lrAfter = JsonSerializer.Serialize(new
            {
                LikelihoodFalsePositivePercent = lrFp,
                LikelihoodFalseNegativePercent = lrFn,
                LikelihoodHeterozygousFalseNegativePercent = lrHet,
            });
            SettingsService.Save();
            // Supporting evidence only (verdicts unchanged), but the model behind a shown number is audited.
            if (_db != null && lrBefore != lrAfter)
                _db.AppendAudit("update_likelihood_model", "settings", "lab", null, lrBefore, lrAfter);
            // A security safeguard: changing it is audited even though it does not affect analysis.
            if (_db != null && lockChanged)
                _db.AppendAudit("update_session_lock", "settings", "lab", null, lockBefore,
                    JsonSerializer.Serialize(new { SessionLockMinutes = lockMinutes, SessionLockLocksWindows = lockWindows }));
            // The report layout is recorded with every issued report, so a change to it is audited.
            var templateAfter = ReportTemplate.SnapshotJson(AppSettings.Current);
            if (_db != null && templateBefore != templateAfter)
                _db.AppendAudit(ReportTemplate.AuditAction, "settings", "report_template",
                    "Layout " + ReportTemplate.Version(AppSettings.Current), templateBefore, templateAfter);
            if (_db != null && titerBefore != titerAfter)
                _db.AppendAudit("update_titer_settings", "settings", "lab", null, titerBefore, titerAfter);
            var after = JsonSerializer.Serialize(AppSettings.Current.ClinicalSnapshot());
            if (_db != null && before != after)
                _db.AppendAudit("update_settings", "settings", "lab", null, before, after);
            if (_db != null && evidenceBefore != evidenceAfter)
                _db.AppendAudit("update_settings", "settings", "lab", null, evidenceBefore, evidenceAfter);
            // Grades offered and their spellings change how results are entered: audited, though the analysis is unchanged.
            if (_db != null && entryBefore != entryAfter)
                _db.AppendAudit("update_reaction_entry", "settings", "lab", null, entryBefore, entryAfter);
            DialogResult = true;
        }

        /// <summary>The round 3 evidence settings, for the audit trail.</summary>
        private static string EvidenceSettingsJson(LabSettings s) => JsonSerializer.Serialize(new
        {
            s.IdentificationRuleMode,
            s.RuleoutExcludedCellCount,
            s.WeakBatchMode,
            s.WeakBatchHeterozygousFalseNegativePercent,
            s.AntibodyPriorOverrides,
            s.ReconsiderationLikelihoodRatio,
            s.ReconsiderationSingleCellLikelihoodRatio,
            s.SolverConsidersRuledOut,
            s.SolverStrengthUnmasking,
            s.SolverCombinationBoostGrades,
        });
    }
}

using System;
using System.Windows;
using HemoIQ.Services;
using HemoIQ.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace HemoIQ
{
    /// <summary>
    /// Training mode. Entering it builds a second service container on a fresh training database
    /// (<see cref="TrainingWorkspace"/>) and a second main window with the training banner; the
    /// laboratory window is hidden until training ends, when the training window and its database
    /// are disposed and the workspace file is deleted. Commands that bring outside data in or change
    /// workstation settings (Preferences, imports, archive restore, purge, demo data) are disabled
    /// in the training window.
    /// </summary>
    public partial class MainWindow
    {
        private Views.Dialogs.TrainingCasesWindow? _trainingCases;

        private static readonly RelayCommand Disabled = new(() => { }, () => false);

        private void WireTrainingCommands(MainViewModel vm)
        {
            if (vm.IsTrainingMode)
            {
                Title = "HemoIQ — TRAINING MODE (not patient data)";
                vm.ShowSettingsCommand = Disabled;
                vm.ShowPurgeDatabaseCommand = Disabled;
                vm.ShowOpenArchiveCommand = Disabled;
                vm.ImportConfigurationCommand = Disabled;
                vm.LoadDemoDataCommand = Disabled;
                vm.ShowTrainingModeCommand = Disabled;
                vm.ShowCompetencyResultsCommand = Disabled;
                vm.ShowProficiencyCommand = Disabled;
                vm.ShowTrainingCasesCommand = new RelayCommand(ShowTrainingCases);
                vm.LeaveTrainingCommand = new RelayCommand(Close);
                return;
            }
            vm.ShowTrainingModeCommand = new RelayCommand(StartTraining, () => vm.IsNotBusy);
            vm.ShowCompetencyResultsCommand = new RelayCommand(ShowCompetencyResults);
            vm.ShowTrainingCasesCommand = Disabled;
            vm.LeaveTrainingCommand = Disabled;
        }

        private async System.Threading.Tasks.Task TrainingWindowLoadedAsync()
        {
            ViewModel.PanelsVM.Refresh();
            ViewModel.RefreshSession();
            await ViewModel.WorklistVM.RefreshAsync();
            ViewModel.SetStatus("TRAINING MODE: known-answer cases, not patient data. Open Training cases to start.");
            ShowTrainingCases();
        }

        private void ShowTrainingCases()
        {
            if (ViewModel.Training is not { } session) return;
            _trainingCases ??= new Views.Dialogs.TrainingCasesWindow(ViewModel, session) { Owner = this };
            _trainingCases.Show();
            _trainingCases.Activate();
        }

        private void ConfirmLeaveTraining(MainViewModel vm, System.ComponentModel.CancelEventArgs e)
        {
            var session = vm.Training;
            var warning = session is { Finished: false, Scores.Count: > 0 }
                ? "\n\nThis competency session has not been recorded; its scores will be lost. Use Finish session in Training cases to record it."
                : "";
            if (MessageBox.Show(this, "Leave training mode and return to the laboratory database? The training workspace is deleted." + warning,
                    "Leave training mode", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            // Grades typed in training must never be offered for recovery into a laboratory run.
            vm.ReactionsVM.DiscardDraft();
            _housekeeping.Stop();
            System.Windows.Input.InputManager.Current.PreProcessInput -= OnPreProcessInput;
            _trainingCases?.CloseForGood();
            vm.Dispose();
        }

        /// <summary>Tools › Training Mode: choose the cases, build the workspace, and switch to the training window.</summary>
        private void StartTraining()
        {
            if (ViewModel.ReactionsVM.UnsavedGradesDescription is string unsaved)
            {
                MessageBox.Show(this, $"Save or discard the unsaved grades first ({unsaved}).", "Training mode",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            TrainingCaseLibrary library;
            try
            {
                library = TrainingCaseLibrary.LoadEmbedded();
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(this, ex.Message, "Training mode", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            var login = ViewModel.Session.CurrentLogin;
            var dlg = new Views.Dialogs.TrainingStartDialog(library, login) { Owner = this };
            if (dlg.ShowDialog() != true) return;

            ServiceProvider provider;
            MainWindow window;
            string path;
            try
            {
                path = TrainingWorkspace.Prepare(library, dlg.CaseIds, ViewModel.Settings);
                var session = new TrainingSession(ViewModel.Database, library, dlg.CaseIds, login, path);
                provider = AppServices.Build(path, loadSettings: false, training: session);
                window = provider.GetRequiredService<MainWindow>();
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException or UnauthorizedAccessException
                                           or System.Data.Common.DbException)
            {
                AppLog.Error("Training mode could not start", ex);
                MessageBox.Show(this, $"Training mode could not start: {ex.Message}", "Training mode",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            AppLog.Info($"Training mode started by {login} with {dlg.CaseIds.Count} case(s).");
            window.Closed += (_, _) =>
            {
                provider.Dispose();
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                TrainingWorkspace.Delete(path);
                if (Application.Current != null) Application.Current.MainWindow = this;
                AppLog.Info("Training mode ended; training workspace deleted.");
                Show();
                Activate();
                ViewModel.RefreshAll();
                ViewModel.SetStatus("Left training mode. You are back in the laboratory database.");
            };
            Hide();
            // Dialogs opened from view models are owned by the application's main window.
            if (Application.Current != null) Application.Current.MainWindow = window;
            window.Show();
        }

        /// <summary>Tools › Competency Results (Supervisors and Administrators).</summary>
        private void ShowCompetencyResults()
        {
            var db = ViewModel.Database;
            if (!AccessControl.Can(db, Permission.SupervisorReview))
            {
                MessageBox.Show(this, "Competency results are available to Supervisors and Administrators.", "Competency results",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            new Views.Dialogs.CompetencyResultsDialog(db.GetCompetencyRecords()) { Owner = this }.ShowDialog();
        }
    }
}

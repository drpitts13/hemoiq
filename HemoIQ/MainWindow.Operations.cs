using HemoIQ.Resources;
using System;
using System.Windows;
using HemoIQ.Services;
using HemoIQ.ViewModels;

namespace HemoIQ
{
    /// <summary>
    /// Quality and operations commands: proficiency testing (#50), the validation report (#45) and the
    /// diagnostics bundle (#47).
    /// </summary>
    public partial class MainWindow
    {
        private void WireOperationsCommands(MainViewModel vm)
        {
            // Survey records belong to the laboratory database; training disables the command (MainWindow.Training.cs).
            if (!vm.IsTrainingMode)
                vm.ShowProficiencyCommand = new RelayCommand(() => new Views.Dialogs.ProficiencyDialog(ViewModel.Database) { Owner = this }.ShowDialog());
            vm.ShowValidationReportCommand = new AsyncRelayCommand(WriteValidationReportAsync);
            vm.CreateDiagnosticsBundleCommand = new RelayCommand(CreateDiagnosticsBundle);
        }

        /// <summary>Tools &gt; Validation Report: choose a folder, run the self-test in the background, open the summary.</summary>
        private async System.Threading.Tasks.Task WriteValidationReportAsync()
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Strings.Main_Msg_FolderValidationReport };
            if (dlg.ShowDialog(this) != true) return;
            var folder = dlg.FolderName;
            var db = ViewModel.Database;
            var schema = new Validation.DatabaseSchemaInfo(db.IsSqlServer ? "SQL Server" : "SQLite", db.DatabaseDisplayName, db.SchemaVersion, "");
            Validation.ValidationReportResult result;
            try
            {
                ViewModel.SetStatus(Strings.Main_Msg_WritingValidationReportSelfTestRuns);
                result = await System.Threading.Tasks.Task.Run(() =>
                    Validation.ValidationReport.Write(folder, AppContext.BaseDirectory, null, schema));
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, Strings.Main_Msg_ValidationReport, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ViewModel.SetStatus(Strings.Format(nameof(Strings.Main_Msg_ValidationReportWritten), (result.Passed ? Strings.Main_Msg_Pass : Strings.Main_Msg_FAIL)));
            if (MessageBox.Show(this, Strings.Format(nameof(Strings.Main_Msg_ValidationReportWasWrittenOpenSummary), (result.Passed ? Strings.Main_Msg_NoSectionFailed : Strings.Main_Msg_SectionFAILED), result.Folder),
                    Strings.Main_Msg_ValidationReport, MessageBoxButton.YesNo, result.Passed ? MessageBoxImage.Information : MessageBoxImage.Warning) == MessageBoxResult.Yes)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(result.SummaryPath) { UseShellExecute = true })?.Dispose();
        }

        /// <summary>Help &gt; Create Diagnostics Bundle: logs, Preferences without secrets, versions; never the database.</summary>
        private void CreateDiagnosticsBundle()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = Strings.Main_Msg_SaveDiagnosticsBundle,
                Filter = "Zip (*.zip)|*.zip",
                FileName = DiagnosticsBundle.DefaultFileName(DateTime.Now),
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                var result = DiagnosticsBundle.Create(dlg.FileName, ViewModel.Settings.Current, Data.Providers.DatabaseConnectionStore.Load(),
                    DatabaseInfo.From(ViewModel.Database));
                MessageBox.Show(this, Strings.Format(nameof(Strings.Main_Msg_SavedLogFileSPreferencesSecrets), result.Path, result.LogFiles), Strings.Main_Msg_DiagnosticsBundle,
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, Strings.Main_Msg_DiagnosticsBundle, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}

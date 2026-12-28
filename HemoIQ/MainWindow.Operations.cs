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
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Folder for the validation report" };
            if (dlg.ShowDialog(this) != true) return;
            var folder = dlg.FolderName;
            var db = ViewModel.Database;
            var schema = new Validation.DatabaseSchemaInfo(db.IsSqlServer ? "SQL Server" : "SQLite", db.DatabaseDisplayName, db.SchemaVersion, "");
            Validation.ValidationReportResult result;
            try
            {
                ViewModel.SetStatus("Writing the validation report (the self-test runs the antibody study; this takes a few minutes)…");
                result = await System.Threading.Tasks.Task.Run(() =>
                    Validation.ValidationReport.Write(folder, AppContext.BaseDirectory, null, schema));
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "Validation report", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ViewModel.SetStatus($"Validation report written: {(result.Passed ? "pass" : "FAIL")}.");
            if (MessageBox.Show(this, $"The validation report was written ({(result.Passed ? "no section failed" : "a section FAILED")}):\n\n{result.Folder}\n\nOpen the summary now?",
                    "Validation report", MessageBoxButton.YesNo, result.Passed ? MessageBoxImage.Information : MessageBoxImage.Warning) == MessageBoxResult.Yes)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(result.SummaryPath) { UseShellExecute = true })?.Dispose();
        }

        /// <summary>Help &gt; Create Diagnostics Bundle: logs, Preferences without secrets, versions; never the database.</summary>
        private void CreateDiagnosticsBundle()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Save the diagnostics bundle",
                Filter = "Zip (*.zip)|*.zip",
                FileName = DiagnosticsBundle.DefaultFileName(DateTime.Now),
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                var result = DiagnosticsBundle.Create(dlg.FileName, ViewModel.Settings.Current, Data.Providers.DatabaseConnectionStore.Load(),
                    DatabaseInfo.From(ViewModel.Database));
                MessageBox.Show(this, $"Saved {result.Path} with {result.LogFiles} log file(s), Preferences (secrets removed) and versions. " +
                                      "It contains no database and no patient data.", "Diagnostics bundle",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "Diagnostics bundle", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}

using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Services;
using Microsoft.Data.SqlClient;
using Microsoft.Win32;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>Tools → Move Database to SQL Server. The work is done by <see cref="SqlServerMigration"/>.</summary>
    public partial class MoveToSqlServerDialog : Window
    {
        private bool _running;

        /// <summary>Set after a committed move that also pointed this workstation at SQL Server.</summary>
        public bool SwitchedToSqlServer { get; private set; }

        public MoveToSqlServerDialog(DatabaseService db)
        {
            InitializeComponent();
            SourceBox.Text = db.IsSqlServer ? DatabaseService.DefaultDbPath() : db.DbPath;
        }

        /// <summary>The connection string the boxes describe: Windows authentication, encrypted.</summary>
        public static string BuildConnectionString(string server, string database, bool trustCertificate) =>
            new SqlConnectionStringBuilder
            {
                DataSource = server.Trim(),
                InitialCatalog = database.Trim(),
                IntegratedSecurity = true,
                Encrypt = SqlConnectionEncryptOption.Mandatory,
                TrustServerCertificate = trustCertificate,
            }.ConnectionString;

        private void BrowseClick(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Choose the HemoIQ SQLite database",
                Filter = "HemoIQ database (*.db)|*.db|All files (*.*)|*.*",
            };
            if (File.Exists(SourceBox.Text)) dlg.FileName = SourceBox.Text;
            if (dlg.ShowDialog(this) == true) SourceBox.Text = dlg.FileName;
        }

        private bool TryRead(out string source, out DatabaseTarget? target)
        {
            source = SourceBox.Text.Trim();
            target = null;
            if (!File.Exists(source))
            {
                Show("Choose the SQLite database file to move.");
                return false;
            }
            if (string.IsNullOrWhiteSpace(ServerBox.Text) || string.IsNullOrWhiteSpace(DatabaseBox.Text))
            {
                Show("Enter the SQL Server name and the database name.");
                return false;
            }
            target = DatabaseTarget.ForSqlServer(
                BuildConnectionString(ServerBox.Text, DatabaseBox.Text, TrustCertificateCheck.IsChecked == true));
            return true;
        }

        private void Show(string message) =>
            MessageBox.Show(this, message, "Move Database to SQL Server", MessageBoxButton.OK, MessageBoxImage.Information);

        private async void TestClick(object sender, RoutedEventArgs e)
        {
            if (!TryRead(out var source, out var target)) return;
            await RunAsync(source, target!, commit: false);
        }

        private async void MoveClick(object sender, RoutedEventArgs e)
        {
            if (!TryRead(out var source, out var target)) return;
            if (MessageBox.Show(this,
                    $"Copy {source}\ninto {target!.Describe()}?\n\n" +
                    "No other workstation should use HemoIQ until the move has finished. " +
                    "The SQLite file is backed up first and is not changed by the move.",
                    "Move Database to SQL Server", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                return;
            var report = await RunAsync(source, target, commit: true);
            if (report == null) return;

            if (UseAfterCheck.IsChecked == true)
            {
                try
                {
                    var file = DatabaseTarget.SaveSqlServerConfiguration(target.ConnectionString!);
                    SwitchedToSqlServer = true;
                    ReportBox.AppendText($"{Environment.NewLine}This workstation now uses the SQL Server database ({file}).{Environment.NewLine}");
                    Show("The database was moved. Close and restart HemoIQ to work in the shared database.\n\n" +
                         "Until you restart, changes go to the old SQLite file and will not be in SQL Server.");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    ReportBox.AppendText($"{Environment.NewLine}Could not write {DatabaseTarget.ConfigFilePath}: {ex.Message}{Environment.NewLine}");
                    Show($"The database was moved, but this workstation could not be switched to it:\n{ex.Message}\n\n" +
                         $"Ask IT to create {DatabaseTarget.ConfigFilePath} as described in Help.");
                }
            }
            else
            {
                Show("The database was moved. Point each workstation at it as described in Help, then restart HemoIQ there.");
            }
        }

        private async Task<MigrationReport?> RunAsync(string source, DatabaseTarget target, bool commit)
        {
            SetRunning(true);
            ReportBox.Clear();
            var progress = new Progress<string>(line => ReportBox.AppendText(line + Environment.NewLine));
            var labJson = SettingsService.LabWideJson(AppSettings.Current);
            var login = AccessControl.CurrentLogin;
            try
            {
                var report = await Task.Run(() =>
                    SqlServerMigration.Run(source, target, commit, labJson, login, progress));
                ReportBox.AppendText(Environment.NewLine + report.ToText());
                AppLog.Info($"Database move ({(commit ? "committed" : "test")}) to {target.Describe()}: {report.TotalRows} rows.");
                return report;
            }
            catch (Exception ex) when (ex is InvalidOperationException or SqlException or IOException
                                           or UnauthorizedAccessException or ArgumentException)
            {
                AppLog.Error("Database move failed", ex);
                ReportBox.AppendText(Environment.NewLine + "The move did not complete. Nothing was saved in SQL Server." +
                                     Environment.NewLine + ex.Message + Environment.NewLine);
                return null;
            }
            finally
            {
                SetRunning(false);
            }
        }

        private void SetRunning(bool running)
        {
            _running = running;
            TestButton.IsEnabled = MoveButton.IsEnabled = CloseButton.IsEnabled = !running;
        }

        private void CloseClick(object sender, RoutedEventArgs e) => Close();

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // A move in progress finishes or rolls back on its own; closing the window mid-way would hide its result.
            if (_running) e.Cancel = true;
            base.OnClosing(e);
        }
    }
}

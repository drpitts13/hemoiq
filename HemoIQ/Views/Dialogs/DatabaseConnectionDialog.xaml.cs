using HemoIQ.Resources;
using System;
using System.Text.Json;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Data.Providers;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// Tools &gt; Database Connection (#44): the local SQLite file or a shared SQL Server database
    /// for this workstation. Administrator only; Test connection signs in without changing anything;
    /// Save writes database.json (the password DPAPI-protected) and records the change (without any
    /// password) in the audit log. The new connection is used from the next start.
    /// </summary>
    public partial class DatabaseConnectionDialog : Window
    {
        public const string ChangedAction = "database_connection_changed";

        private readonly DatabaseService _db;
        private readonly DatabaseConnectionSettings _original;
        private readonly string _path;

        /// <summary>The saved settings after Save.</summary>
        public DatabaseConnectionSettings? Saved { get; private set; }

        /// <param name="path">The file to write; the per-user database.json when null.</param>
        public DatabaseConnectionDialog(DatabaseService db, DatabaseConnectionSettings current, string? path = null)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
            _original = (current ?? throw new ArgumentNullException(nameof(current))).Clone();
            _path = path ?? DatabaseConnectionStore.UserFilePath;
            InitializeComponent();
            CurrentText.Text = Strings.Format(nameof(Strings.DatabaseConnectionDialog_Msg_UseNow), db.DatabaseDisplayName) + (db.IsSqlServer ? "" : $" ({db.DbPath})") + ".";
            ServerBox.Text = _original.Server;
            DatabaseBox.Text = _original.Database;
            UserBox.Text = _original.UserName ?? "";
            EncryptBox.IsChecked = _original.Encrypt;
            TrustBox.IsChecked = _original.TrustServerCertificate;
            ArtifactBox.Text = _original.ArtifactFolder ?? "";
            (_original.Authentication == SqlServerAuthentication.SqlLogin ? SqlLoginRadio : WindowsAuthRadio).IsChecked = true;
            (_original.IsSqlServer ? SqlServerRadio : SqliteRadio).IsChecked = true;
            var admin = AccessControl.IsAdministrator(db);
            SaveButton.IsEnabled = admin;
            if (!admin)
                TestResultText.Text = Strings.DatabaseConnectionDialog_Msg_ViewOnlyOnlyAdministratorCanChange;
            UpdateEnabled();
        }

        private void Provider_Changed(object sender, RoutedEventArgs e) => UpdateEnabled();

        private void Auth_Changed(object sender, RoutedEventArgs e) => UpdateEnabled();

        private void UpdateEnabled()
        {
            if (ServerFields == null) return;
            var server = SqlServerRadio.IsChecked == true;
            ServerFields.IsEnabled = server;
            TestButton.IsEnabled = server;
            var sqlLogin = SqlLoginRadio.IsChecked == true;
            UserBox.IsEnabled = sqlLogin;
            PasswordBox.IsEnabled = sqlLogin;
        }

        /// <summary>The settings as entered; a new password is protected with DPAPI at once, an empty one keeps the stored one.</summary>
        public DatabaseConnectionSettings Entered()
        {
            var s = _original.Clone();
            s.Provider = SqlServerRadio.IsChecked == true ? DatabaseProviderKind.SqlServer : DatabaseProviderKind.Sqlite;
            s.Server = ServerBox.Text.Trim();
            s.Database = DatabaseBox.Text.Trim();
            s.Authentication = SqlLoginRadio.IsChecked == true ? SqlServerAuthentication.SqlLogin : SqlServerAuthentication.Windows;
            s.Encrypt = EncryptBox.IsChecked == true;
            s.TrustServerCertificate = TrustBox.IsChecked == true;
            s.ArtifactFolder = string.IsNullOrWhiteSpace(ArtifactBox.Text) ? null : ArtifactBox.Text.Trim();
            if (s.Authentication == SqlServerAuthentication.SqlLogin)
            {
                s.UserName = UserBox.Text.Trim();
                if (PasswordBox.SecurePassword.Length > 0)
                    s.ProtectedPassword = DatabaseConnectionSettings.ProtectPassword(PasswordBox.Password);
            }
            else
            {
                s.UserName = null;
                s.ProtectedPassword = null;
            }
            return s;
        }

        private async void Test_Click(object sender, RoutedEventArgs e)
        {
            var settings = Entered();
            TestButton.IsEnabled = false;
            TestResultText.Text = Strings.DatabaseConnectionDialog_Msg_Connecting;
            try
            {
                var result = await System.Threading.Tasks.Task.Run(() => SqlServerConnectionTest.Run(settings));
                TestResultText.Text = result.Message;
            }
            finally
            {
                TestButton.IsEnabled = true;
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            var settings = Entered();
            if (settings.Validate() is string problem)
            {
                TestResultText.Text = problem;
                return;
            }
            try
            {
                Save(_db, settings, _path);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException or System.Data.Common.DbException)
            {
                MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Saved = settings;
            MessageBox.Show(this,
                Strings.Format(nameof(Strings.DatabaseConnectionDialog_Msg_SavedHemoIQWillUseNextStart), settings.DisplayName) +
                (settings.IsSqlServer && !_db.IsSqlServer
                    ? Strings.DatabaseConnectionDialog_Msg_BringWorkstationSExistingDataInto
                    : ""),
                Title, MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
        }

        /// <summary>Writes the settings (Administrator only) and audits the change without the password.</summary>
        public static void Save(DatabaseService db, DatabaseConnectionSettings settings, string? path = null)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(settings);
            AccessControl.DemandAdministrator(db, "change the database connection");
            DatabaseConnectionStore.Save(settings, path);
            db.AppendAudit(ChangedAction, "database", settings.DisplayName, null, afterJson: JsonSerializer.Serialize(new
            {
                provider = settings.Provider.ToString(),
                server = settings.IsSqlServer ? settings.Server : null,
                database = settings.IsSqlServer ? settings.Database : null,
                authentication = settings.IsSqlServer ? settings.Authentication.ToString() : null,
                user = settings.IsSqlServer ? settings.UserName : null,
                encrypt = settings.Encrypt,
                trustServerCertificate = settings.TrustServerCertificate,
                takesEffect = Strings.DatabaseConnectionDialog_Msg_NextStart,
            }));
        }
    }
}

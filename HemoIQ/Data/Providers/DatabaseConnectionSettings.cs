using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HemoIQ.Services;
using Microsoft.Data.SqlClient;

namespace HemoIQ.Data.Providers
{
    /// <summary>Where the laboratory database lives (#44).</summary>
    public enum DatabaseProviderKind
    {
        /// <summary>A SQLite file on this workstation (the default; one workstation).</summary>
        Sqlite,

        /// <summary>A shared Microsoft SQL Server database (several workstations).</summary>
        SqlServer,
    }

    /// <summary>How HemoIQ signs in to SQL Server.</summary>
    public enum SqlServerAuthentication
    {
        /// <summary>Integrated security: the signed-in Windows account (recommended).</summary>
        Windows,

        /// <summary>A SQL Server login; the password is stored protected with Windows DPAPI.</summary>
        SqlLogin,
    }

    /// <summary>
    /// The database connection of this workstation: SQLite file (default) or SQL Server. Kept in
    /// database.json beside settings.json (see <see cref="DatabaseConnectionStore"/>), not in the lab
    /// settings, because it differs per workstation and must be read before the database opens.
    /// A change takes effect at the next start. A SQL login password is never stored in plain text:
    /// <see cref="ProtectedPassword"/> holds it encrypted with DPAPI (LocalMachine scope), so it can
    /// only be decrypted on this computer.
    /// </summary>
    public sealed class DatabaseConnectionSettings
    {
        public const string DefaultDatabaseName = "HemoIQ";
        public const int MaxNameLength = 128;

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public DatabaseProviderKind Provider { get; set; } = DatabaseProviderKind.Sqlite;

        /// <summary>SQL Server instance, for example <c>LABSQL01\HEMOIQ</c> or <c>(localdb)\MSSQLLocalDB</c>.</summary>
        public string Server { get; set; } = string.Empty;

        /// <summary>The database on that instance.</summary>
        public string Database { get; set; } = DefaultDatabaseName;

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public SqlServerAuthentication Authentication { get; set; } = SqlServerAuthentication.Windows;

        /// <summary>The SQL login (SQL login authentication only).</summary>
        public string? UserName { get; set; }

        /// <summary>The SQL login password, DPAPI-protected (base64). Never the plain password.</summary>
        public string? ProtectedPassword { get; set; }

        /// <summary>Encrypt the connection (TLS). On by default.</summary>
        public bool Encrypt { get; set; } = true;

        /// <summary>Accept the server's certificate without validating it (only for a server without a trusted certificate).</summary>
        public bool TrustServerCertificate { get; set; }

        /// <summary>Seconds to wait when connecting.</summary>
        public int ConnectTimeoutSeconds { get; set; } = 15;

        /// <summary>
        /// Folder for imported panel source files (artifacts) when the database is on SQL Server. Use a
        /// share every workstation can reach, so each one can open what another imported. Empty: a
        /// folder in this user's data folder.
        /// </summary>
        public string? ArtifactFolder { get; set; }

        /// <summary>
        /// The keyed audit hash key file (#23), for example <c>\\labfs01\HemoIQ-keys\audit.key</c>: on a share
        /// every HemoIQ user can read but the database administrator cannot. Created by the first
        /// workstation that needs it. Empty: the SQL Server audit log carries the unkeyed chain only.
        /// </summary>
        public string? AuditKeyFile { get; set; }

        /// <summary>
        /// SQL Server (#30): the folder <em>on the database server</em> (or a UNC share the SQL Server service
        /// account can write) that Tools &gt; Back Up Now writes its copy-only backup to. Empty: the instance's
        /// default backup directory.
        /// </summary>
        public string? ServerBackupFolder { get; set; }

        [JsonIgnore]
        public bool IsSqlServer => Provider == DatabaseProviderKind.SqlServer;

        /// <summary>A short description for the title bar, the log and the backup status (no password).</summary>
        [JsonIgnore]
        public string DisplayName => IsSqlServer
            ? $"SQL Server {Server.Trim()} / {Database.Trim()}"
            : "SQLite file";

        /// <summary>The problem with these settings in plain words, or null when they can be used.</summary>
        public string? Validate()
        {
            if (!IsSqlServer) return null;
            if (string.IsNullOrWhiteSpace(Server)) return "Enter the SQL Server name (for example LABSQL01\\HEMOIQ).";
            if (Server.Trim().Length > MaxNameLength) return "The server name is too long.";
            if (string.IsNullOrWhiteSpace(Database)) return "Enter the database name.";
            var db = Database.Trim();
            if (db.Length > MaxNameLength) return "The database name is too long.";
            if (db.IndexOfAny(new[] { '[', ']', '\'', '"', ';' }) >= 0)
                return "The database name cannot contain brackets, quotes or semicolons.";
            if (Authentication == SqlServerAuthentication.SqlLogin)
            {
                if (string.IsNullOrWhiteSpace(UserName)) return "Enter the SQL login name.";
                if (string.IsNullOrEmpty(ProtectedPassword)) return "Enter the SQL login password.";
            }
            if (ConnectTimeoutSeconds is < 1 or > 300) return "The connect timeout must be 1–300 seconds.";
            return null;
        }

        /// <summary>The SqlClient connection string. Multiple active result sets are on (a reader may stay open while another command runs).</summary>
        public string BuildSqlServerConnectionString(string? databaseOverride = null)
        {
            var b = new SqlConnectionStringBuilder
            {
                DataSource = Server.Trim(),
                InitialCatalog = databaseOverride ?? Database.Trim(),
                Encrypt = Encrypt,
                TrustServerCertificate = TrustServerCertificate,
                ConnectTimeout = ConnectTimeoutSeconds,
                MultipleActiveResultSets = true,
                ApplicationName = "HemoIQ",
                Pooling = false,
            };
            if (Authentication == SqlServerAuthentication.Windows)
            {
                b.IntegratedSecurity = true;
            }
            else
            {
                b.UserID = (UserName ?? string.Empty).Trim();
                b.Password = UnprotectPassword(ProtectedPassword);
            }
            return b.ConnectionString;
        }

        public DatabaseConnectionSettings Clone() => (DatabaseConnectionSettings)MemberwiseClone();

        // ── DPAPI ───────────────────────────────────────────────────────────

        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("HemoIQ.SqlServer.Password.v1");

        /// <summary>Encrypts a password with DPAPI (LocalMachine scope) for <see cref="ProtectedPassword"/>.</summary>
        public static string ProtectPassword(string password)
        {
            ArgumentNullException.ThrowIfNull(password);
            var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(password), Entropy, DataProtectionScope.LocalMachine);
            return Convert.ToBase64String(bytes);
        }

        /// <summary>Decrypts <see cref="ProtectedPassword"/>; only works on the computer that protected it.</summary>
        internal static string UnprotectPassword(string? protectedPassword)
        {
            if (string.IsNullOrEmpty(protectedPassword)) return string.Empty;
            try
            {
                var bytes = ProtectedData.Unprotect(Convert.FromBase64String(protectedPassword), Entropy, DataProtectionScope.LocalMachine);
                return Encoding.UTF8.GetString(bytes);
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                throw new InvalidOperationException(
                    "The stored SQL Server password cannot be decrypted on this computer. Enter it again in Database Connection.", ex);
            }
        }
    }

    /// <summary>
    /// Reads and writes <see cref="DatabaseConnectionSettings"/>. Read order: the file named by the
    /// HEMOIQ_DB_CONFIG environment variable; %ProgramData%\HemoIQ\database.json (deployed by lab IT
    /// for every user of the workstation); %AppData%\HemoIQ\database.json (written by Database
    /// Connection). No file means the SQLite default. Tests never see the ProgramData file.
    /// </summary>
    public static class DatabaseConnectionStore
    {
        public const string FileName = "database.json";
        public const string EnvironmentVariable = "HEMOIQ_DB_CONFIG";

        private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

        /// <summary>The per-user file the dialog writes.</summary>
        public static string UserFilePath => Path.Combine(AppDataPaths.Root, FileName);

        /// <summary>The machine-wide file lab IT may deploy (ignored while tests override the data root).</summary>
        public static string? MachineFilePath => AppDataPaths.RootOverride != null
            ? null
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), AppDataPaths.FolderName, FileName);

        /// <summary>The file the settings come from, or null when none exists (SQLite default).</summary>
        public static string? ActiveFilePath()
        {
            var env = Environment.GetEnvironmentVariable(EnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(env)) return env;
            if (MachineFilePath is string machine && File.Exists(machine)) return machine;
            return File.Exists(UserFilePath) ? UserFilePath : null;
        }

        /// <summary>The workstation's settings; the SQLite default when no file exists.</summary>
        public static DatabaseConnectionSettings Load() => Load(ActiveFilePath());

        public static DatabaseConnectionSettings Load(string? path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return new DatabaseConnectionSettings();
            try
            {
                return JsonSerializer.Deserialize<DatabaseConnectionSettings>(File.ReadAllText(path), Json)
                       ?? new DatabaseConnectionSettings();
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"The database connection file {path} cannot be read: {ex.Message}", ex);
            }
        }

        /// <summary>Writes the per-user file (or <paramref name="path"/>). Takes effect at the next start.</summary>
        public static void Save(DatabaseConnectionSettings settings, string? path = null)
        {
            ArgumentNullException.ThrowIfNull(settings);
            path ??= UserFilePath;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(settings, Json));
        }
    }
}

using System;
using System.IO;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace HemoIQ.Data
{
    public enum DatabaseProvider
    {
        /// <summary>One local file, one workstation (the original deployment).</summary>
        Sqlite,
        /// <summary>A shared SQL Server database used by several workstations at once.</summary>
        SqlServer,
    }

    /// <summary>
    /// Which database HemoIQ opens. SQLite remains the default. A shared SQL Server database is
    /// used when a connection string is configured, in this order:
    /// <list type="number">
    /// <item>the <c>HEMOIQ_SQLSERVER</c> environment variable (a connection string);</item>
    /// <item><c>%ProgramData%\HemoIQ\database.json</c>:
    /// <c>{ "provider": "SqlServer", "connectionString": "..." }</c>.</item>
    /// </list>
    /// Use Windows authentication (<c>Integrated Security=True</c>) so that the database login is
    /// the same Windows identity HemoIQ records on the audit trail and checks against its user list.
    /// </summary>
    public sealed class DatabaseTarget
    {
        public const string SqlServerEnvironmentVariable = "HEMOIQ_SQLSERVER";
        public const string ConfigFileName = "database.json";

        public DatabaseProvider Provider { get; }
        public string? SqlitePath { get; }
        public string? ConnectionString { get; }

        private DatabaseTarget(DatabaseProvider provider, string? sqlitePath, string? connectionString)
        {
            Provider = provider;
            SqlitePath = sqlitePath;
            ConnectionString = connectionString;
        }

        public static DatabaseTarget ForSqlite(string path) => new(DatabaseProvider.Sqlite, path, null);

        public static DatabaseTarget ForSqlServer(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new ArgumentException("A SQL Server connection string is required.", nameof(connectionString));
            // Validates the syntax now, so a typing error is reported at startup with its cause.
            _ = new SqlConnectionStringBuilder(connectionString);
            return new(DatabaseProvider.SqlServer, null, connectionString.Trim());
        }

        public static string ConfigFilePath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "HemoIQ", ConfigFileName);

        /// <summary>The configured shared SQL Server database, or null to use the local SQLite file.</summary>
        public static DatabaseTarget? ConfiguredSqlServer()
        {
            var env = Environment.GetEnvironmentVariable(SqlServerEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(env))
                return ForSqlServer(env);

            var file = ConfigFilePath;
            if (!File.Exists(file)) return null;
            DatabaseConfigFile? config;
            try
            {
                config = JsonSerializer.Deserialize<DatabaseConfigFile>(File.ReadAllText(file),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"{file} is not valid JSON: {ex.Message}", ex);
            }
            if (config == null || string.IsNullOrWhiteSpace(config.Provider)
                || config.Provider.Equals("sqlite", StringComparison.OrdinalIgnoreCase))
                return null;
            if (!config.Provider.Equals("sqlserver", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"{file} names provider \"{config.Provider}\". Use \"SqlServer\" or \"Sqlite\".");
            if (string.IsNullOrWhiteSpace(config.ConnectionString))
                throw new InvalidOperationException($"{file} selects SQL Server but gives no connectionString.");
            return ForSqlServer(config.ConnectionString);
        }

        /// <summary>
        /// Points this workstation at a SQL Server database by writing <see cref="ConfigFilePath"/>.
        /// HemoIQ uses it from the next start. Throws when the folder cannot be written.
        /// </summary>
        public static string SaveSqlServerConfiguration(string connectionString)
        {
            var target = ForSqlServer(connectionString);
            var file = ConfigFilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(
                new DatabaseConfigFile { Provider = "SqlServer", ConnectionString = target.ConnectionString },
                new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
            return file;
        }

        /// <summary>Server and database, never the password: safe to show and to log.</summary>
        public string Describe()
        {
            if (Provider == DatabaseProvider.Sqlite) return SqlitePath ?? "";
            var b = new SqlConnectionStringBuilder(ConnectionString);
            return $"SQL Server {b.DataSource}, database {b.InitialCatalog}";
        }

        private sealed class DatabaseConfigFile
        {
            public string? Provider { get; set; }
            public string? ConnectionString { get; set; }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Threading;
using HemoIQ.Data.Providers;
using HemoIQ.Services;
using Microsoft.Data.SqlClient;

namespace HemoIQ.Data
{
    /// <summary>
    /// The database provider (#44): the SQLite file every workstation used before (the default,
    /// unchanged) or a SQL Server database shared by several workstations. Most of DatabaseService
    /// is written once against ADO.NET base types (<see cref="DbConnection"/>, <see cref="DbCommand"/>,
    /// <see cref="DbDataReader"/>); SQL whose structure differs is written twice with
    /// <see cref="Sql(string, string)"/>; lexical differences are translated by <see cref="SqlServerSql"/>.
    /// <para>
    /// Concurrency on SQL Server: every write transaction (<see cref="RunInTransaction(Action)"/>, which
    /// every audit entry uses) takes the application lock <see cref="WriteLockResource"/> first, so
    /// transactions from different workstations run one after another and the audit hash chain can
    /// never fork. Readers are not blocked when the database has READ_COMMITTED_SNAPSHOT on
    /// (recommended; see docs/SQL_SERVER.md). Edits that a user prepares on screen (confirming an
    /// identification, saving panel typing) carry the row version they started from and are refused
    /// with <see cref="ConcurrencyConflictException"/> when another workstation changed the row meanwhile.
    /// </para>
    /// </summary>
    public partial class DatabaseService
    {
        /// <summary>The SQL Server application lock that serializes write transactions across workstations.</summary>
        public const string WriteLockResource = "HemoIQ.write";

        /// <summary>Milliseconds a write waits for another workstation's transaction before giving up.</summary>
        public const int WriteLockTimeoutMs = 30000;

        /// <summary>Which kind of database this is.</summary>
        public DatabaseProviderKind Provider { get; } = DatabaseProviderKind.Sqlite;

        /// <summary>True when the database is on SQL Server.</summary>
        public bool IsSqlServer => Provider == DatabaseProviderKind.SqlServer;

        /// <summary>The SQL Server connection settings (null for a SQLite file).</summary>
        public DatabaseConnectionSettings? Connection { get; }

        /// <summary>Where the data is, for the title bar, status lines and the log: the file path or the server and database.</summary>
        public string DatabaseDisplayName => IsSqlServer ? Connection!.DisplayName : DbPath;

        /// <summary>
        /// For SQL Server: whether the database has READ_COMMITTED_SNAPSHOT on (readers never wait for
        /// writers). Null for SQLite or when it could not be read.
        /// </summary>
        public bool? ReadCommittedSnapshot { get; private set; }

        /// <summary>
        /// Opens the SQL Server database in <paramref name="connection"/>, creating or upgrading its
        /// schema with the SQL Server migrations (<see cref="SqlServerMigrations"/>). Two workstations
        /// starting at once are safe: migrations run under an application lock.
        /// </summary>
        public DatabaseService(DatabaseConnectionSettings connection, ISessionContext? session = null, ISettingsProvider? settings = null)
        {
            ArgumentNullException.ThrowIfNull(connection);
            if (!connection.IsSqlServer)
                throw new ArgumentException("Use DatabaseService(string) for a SQLite file.", nameof(connection));
            if (connection.Validate() is string problem)
                throw new ArgumentException(problem, nameof(connection));
            Session = session ?? new SessionContext();
            Settings = settings ?? AppSettings.Instance;
            Provider = DatabaseProviderKind.SqlServer;
            Connection = connection.Clone();
            DbPath = connection.DisplayName;
            var conn = new SqlConnection(connection.BuildSqlServerConnectionString());
            _conn = conn;
            try
            {
                conn.Open();
                ConfigureSqlServerSession();
                Initialize();
            }
            catch
            {
                conn.Dispose();
                throw;
            }
        }

        /// <summary>The SQLite file HemoIQ uses when no other database is configured (HEMOIQ_DB, beside the program, or %AppData%).</summary>
        public static string DefaultSqlitePath() => DefaultDbPath();

        /// <summary>Opens the database <paramref name="connection"/> describes: SQL Server, or the SQLite file at <paramref name="sqlitePath"/>.</summary>
        public static DatabaseService OpenConfigured(DatabaseConnectionSettings? connection, string? sqlitePath = null,
            ISessionContext? session = null, ISettingsProvider? settings = null) =>
            connection?.IsSqlServer == true
                ? new DatabaseService(connection, session, settings)
                : new DatabaseService(sqlitePath, session, settings);

        /// <summary>
        /// True when the database was opened with <see cref="OpenReadOnly"/>: no migration ran, and every
        /// change (and every audit entry) is refused.
        /// </summary>
        public bool IsReadOnly { get; }

        /// <summary>
        /// Opens the configured database for reading only (#33, command-line exports): a SQLite file with
        /// Mode=ReadOnly, or SQL Server with ApplicationIntent=ReadOnly. Nothing runs on open (no
        /// migrations, no expiry updates), and the schema must already be the one this software expects.
        /// Writes are refused by <see cref="EnsureCanRecord"/> and by every transaction.
        /// </summary>
        public static DatabaseService OpenReadOnly(DatabaseConnectionSettings? connection, string? sqlitePath = null,
            ISessionContext? session = null, ISettingsProvider? settings = null) =>
            connection?.IsSqlServer == true
                ? new DatabaseService(connection, session, settings, readOnly: true)
                : new DatabaseService(sqlitePath ?? DefaultDbPath(), session, settings, readOnly: true);

        private DatabaseService(string dbPath, ISessionContext? session, ISettingsProvider? settings, bool readOnly)
        {
            if (!File.Exists(dbPath))
                throw new FileNotFoundException($"The HemoIQ database {dbPath} does not exist.", dbPath);
            Session = session ?? new SessionContext();
            Settings = settings ?? AppSettings.Instance;
            DbPath = dbPath;
            IsReadOnly = readOnly;
            _conn = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
            try
            {
                _conn.Open();
                RequireCurrentSchema();
            }
            catch
            {
                _conn.Dispose();
                throw;
            }
        }

        private DatabaseService(DatabaseConnectionSettings connection, ISessionContext? session, ISettingsProvider? settings, bool readOnly)
        {
            if (connection.Validate() is string problem)
                throw new ArgumentException(problem, nameof(connection));
            Session = session ?? new SessionContext();
            Settings = settings ?? AppSettings.Instance;
            Provider = DatabaseProviderKind.SqlServer;
            Connection = connection.Clone();
            DbPath = connection.DisplayName;
            IsReadOnly = readOnly;
            var builder = new SqlConnectionStringBuilder(connection.BuildSqlServerConnectionString())
            {
                ApplicationIntent = ApplicationIntent.ReadOnly,
            };
            var conn = new SqlConnection(builder.ConnectionString);
            _conn = conn;
            try
            {
                conn.Open();
                ConfigureSqlServerSession();
                RequireCurrentSchema();
            }
            catch
            {
                conn.Dispose();
                throw;
            }
        }

        private void RequireCurrentSchema()
        {
            var version = SchemaVersion;
            var expected = IsSqlServer ? SqlServerMigrationList[^1].Number : LatestSchemaVersion;
            if (version != expected)
                throw new InvalidOperationException(
                    $"The database is at schema version {version.ToString(CultureInfo.InvariantCulture)}; this HemoIQ reads version " +
                    $"{expected.ToString(CultureInfo.InvariantCulture)}. Start HemoIQ normally once (it upgrades the database), then export again.");
        }

        private void ConfigureSqlServerSession()
        {
            // Waits on another workstation's locks end with an error instead of hanging the screen.
            ExecNonQuery($"SET LOCK_TIMEOUT {WriteLockTimeoutMs.ToString(CultureInfo.InvariantCulture)}; SET XACT_ABORT OFF;");
            try
            {
                using var cmd = CreateCommand();
                cmd.CommandText = "SELECT is_read_committed_snapshot_on FROM sys.databases WHERE name = DB_NAME()";
                var value = cmd.ExecuteScalar();
                ReadCommittedSnapshot = value == null || value is DBNull ? null : Convert.ToInt64(value, CultureInfo.InvariantCulture) != 0;
            }
            catch (DbException)
            {
                ReadCommittedSnapshot = null;
            }
            if (ReadCommittedSnapshot == false)
                AppLog.Info($"{DatabaseDisplayName}: READ_COMMITTED_SNAPSHOT is off. Readers will wait for writers; " +
                            "ask the database administrator to turn it on (docs/SQL_SERVER.md).");
        }

        /// <summary>The statement for <paramref name="sqlite"/> or <paramref name="sqlServer"/>, by provider.</summary>
        private string Sql(string sqlite, string sqlServer) => IsSqlServer ? sqlServer : sqlite;

        // ── Transactions ────────────────────────────────────────────────────

        /// <summary>The open SQL Server transaction (API-level, so it spans MARS batches), or null.</summary>
        private SqlTransaction? _sqlTransaction;

        /// <summary>True when an earlier failure doomed the SQL Server transaction: only a full rollback is possible.</summary>
        private bool _sqlTransactionDoomed;

        private void BeginSavepoint(string name)
        {
            if (IsReadOnly)
                throw new InvalidOperationException("This database was opened read-only (export); nothing can be changed or audited.");
            if (!IsSqlServer)
            {
                ExecNonQuery($"SAVEPOINT {name}");
                return;
            }
            if (_savepointDepth > 1)
            {
                _sqlTransaction!.Save(name);
                return;
            }
            _sqlTransactionDoomed = false;
            _sqlTransaction = ((SqlConnection)_conn).BeginTransaction(System.Data.IsolationLevel.ReadCommitted);
            try
            {
                ExecNonQuery($@"
                    DECLARE @lock INT;
                    EXEC @lock = sp_getapplock @Resource = N'{WriteLockResource}', @LockMode = N'Exclusive',
                        @LockOwner = N'Transaction', @LockTimeout = {WriteLockTimeoutMs.ToString(CultureInfo.InvariantCulture)};
                    IF @lock < 0
                        THROW 51000, N'Another workstation is still saving to the HemoIQ database. Nothing was saved; try again in a moment.', 1;");
            }
            catch
            {
                EndSqlTransaction(commit: false);
                throw;
            }
        }

        private void RollbackSavepoint(string name)
        {
            if (!IsSqlServer)
            {
                ExecNonQuery($"ROLLBACK TO {name}; RELEASE {name}");
                return;
            }
            if (_savepointDepth > 1)
            {
                if (_sqlTransactionDoomed || _sqlTransaction?.Connection == null) return;
                try
                {
                    _sqlTransaction.Rollback(name);
                }
                catch (Exception ex) when (ex is SqlException or InvalidOperationException)
                {
                    // The server already ended or doomed the transaction; the outermost level rolls back.
                    _sqlTransactionDoomed = true;
                }
                return;
            }
            EndSqlTransaction(commit: false);
        }

        private void ReleaseSavepoint(string name)
        {
            if (!IsSqlServer)
            {
                ExecNonQuery($"RELEASE {name}");
                return;
            }
            if (_savepointDepth > 1) return;
            if (_sqlTransactionDoomed)
            {
                EndSqlTransaction(commit: false);
                throw new InvalidOperationException("A database error ended the transaction; nothing was saved. Try again.");
            }
            EndSqlTransaction(commit: true);
        }

        private void EndSqlTransaction(bool commit)
        {
            var tx = _sqlTransaction;
            _sqlTransaction = null;
            _sqlTransactionDoomed = false;
            if (tx == null) return;
            try
            {
                if (commit)
                    tx.Commit();
                else if (tx.Connection != null)
                    tx.Rollback();
            }
            catch (Exception ex) when (!commit && ex is SqlException or InvalidOperationException)
            {
                // Already rolled back by the server.
            }
            finally
            {
                tx.Dispose();
            }
        }

        private sealed class GatedSqlServerCommand : SqlServerCommand
        {
            private object? _gate;

            public GatedSqlServerCommand(SqlConnection connection, SqlTransaction? transaction, object gate) : base(connection)
            {
                _gate = gate;
                Transaction = transaction;
            }

            protected override void Dispose(bool disposing)
            {
                try
                {
                    base.Dispose(disposing);
                }
                finally
                {
                    var gate = Interlocked.Exchange(ref _gate, null);
                    if (gate != null && disposing && Monitor.IsEntered(gate))
                        Monitor.Exit(gate);
                }
            }
        }

        // ── Schema introspection ────────────────────────────────────────────

        /// <summary>The column names of <paramref name="table"/>, in table order (both providers).</summary>
        public List<string> GetTableColumns(string table)
        {
            if (IsSqlServer) return SqlServerColumnNames(table);
            var list = new List<string>();
            using var cmd = CreateCommand();
            cmd.CommandText = $"PRAGMA table_info({table})";
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(1));
            return list;
        }

        /// <summary>The user tables of the database, in no particular order.</summary>
        public List<string> GetTableNames()
        {
            var list = new List<string>();
            using var cmd = CreateCommand();
            cmd.CommandText = Sql(
                "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'",
                "SELECT name FROM sys.tables WHERE is_ms_shipped = 0");
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(0));
            return list;
        }

        /// <summary>Where imported panel source files are kept: beside the SQLite file, or the configured folder for SQL Server.</summary>
        private string SqlServerArtifactDirectory()
        {
            if (!string.IsNullOrWhiteSpace(Connection?.ArtifactFolder)) return Connection!.ArtifactFolder!.Trim();
            var name = string.Concat((Connection?.Database ?? "HemoIQ").Split(Path.GetInvalidFileNameChars()));
            return Path.Combine(AppDataPaths.Root, "sqlserver-artifacts", name);
        }
    }

    /// <summary>
    /// Another workstation changed the record after this one read it, so the change was not saved
    /// (#44). The message says what to do: reload, review, and try again.
    /// </summary>
    public sealed class ConcurrencyConflictException : InvalidOperationException
    {
        public ConcurrencyConflictException(string message) : base(message) { }
    }
}

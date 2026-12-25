using HemoIQ.Data.Providers;
using Microsoft.Data.SqlClient;

namespace HemoIQ.Tests.Infrastructure;

/// <summary>
/// Throwaway SQL Server databases on LocalDB for the <c>Category=SqlServer</c> tests (#44). Each
/// database has a random name, read committed snapshot on (as recommended for production), and is
/// dropped when the test ends. When LocalDB is not installed the tests are skipped
/// (<see cref="SqlServerFactAttribute"/>), so the default test run never needs SQL Server.
/// <para>
/// Override the server with the HEMOIQ_TEST_SQLSERVER environment variable (for example
/// <c>.\SQLEXPRESS</c>); the default is <c>(localdb)\MSSQLLocalDB</c>.
/// </para>
/// </summary>
public static class LocalDbServer
{
    public const string Category = "SqlServer";

    /// <summary>Set to <c>sqlserver</c> to run the <see cref="IsolatedDatabase"/> tests against LocalDB.</summary>
    public const string ProviderEnvironmentVariable = "HEMOIQ_TEST_PROVIDER";

    public static string Server { get; } =
        Environment.GetEnvironmentVariable("HEMOIQ_TEST_SQLSERVER") is { Length: > 0 } s ? s : @"(localdb)\MSSQLLocalDB";

    private static readonly Lazy<string?> UnavailableReason = new(Probe);

    /// <summary>Null when the server answers; otherwise why the SQL Server tests are skipped.</summary>
    public static string? SkipReason => UnavailableReason.Value;

    public static bool IsAvailable => SkipReason == null;

    /// <summary>True when the environment asks for the shared tests to run on SQL Server.</summary>
    public static bool ProviderRequested =>
        string.Equals(Environment.GetEnvironmentVariable(ProviderEnvironmentVariable), "sqlserver", StringComparison.OrdinalIgnoreCase);

    public static DatabaseConnectionSettings Settings(string database) => new()
    {
        Provider = DatabaseProviderKind.SqlServer,
        Server = Server,
        Database = database,
        Authentication = SqlServerAuthentication.Windows,
        Encrypt = false,
        TrustServerCertificate = true,
        ConnectTimeoutSeconds = 60,
    };

    private static SqlConnection OpenMaster()
    {
        var conn = new SqlConnection(Settings("master").BuildSqlServerConnectionString());
        conn.Open();
        return conn;
    }

    private static string? Probe()
    {
        try
        {
            using var conn = OpenMaster();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT 1";
            cmd.ExecuteScalar();
            return null;
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException or PlatformNotSupportedException)
        {
            return $"SQL Server ({Server}) is not available: {ex.Message}";
        }
    }

    /// <summary>Creates an empty database with a random name and returns the name.</summary>
    public static string CreateDatabase()
    {
        var name = "HemoIQTest_" + Guid.NewGuid().ToString("N");
        // CREATE DATABASE copies 'model' under an exclusive lock: one at a time, retried when busy.
        lock (CreateGate)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    using var conn = OpenMaster();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandTimeout = 120;
                    cmd.CommandText = $"CREATE DATABASE [{name}]; ALTER DATABASE [{name}] SET READ_COMMITTED_SNAPSHOT ON;";
                    cmd.ExecuteNonQuery();
                    return name;
                }
                catch (SqlException ex) when (ex.Number == 1807 && attempt < 10)
                {
                    DropDatabase(name);
                    Thread.Sleep(500 * attempt);
                }
            }
        }
    }

    private static readonly object CreateGate = new();

    /// <summary>
    /// Empties every table of a test database that has the HemoIQ schema, as a new database is:
    /// no rows, identities restart at 1, the audit chain head at 0, the default role permissions.
    /// </summary>
    public static void Reset(string name)
    {
        using var conn = new SqlConnection(Settings(name).BuildSqlServerConnectionString());
        conn.Open();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandTimeout = 120;
            cmd.CommandText = """
                SET NOCOUNT ON;
                IF OBJECT_ID(N'schema_version', N'U') IS NULL RETURN;
                DECLARE @sql NVARCHAR(MAX) = N'';
                SELECT @sql += N'ALTER TABLE ' + QUOTENAME(name) + N' NOCHECK CONSTRAINT ALL;' FROM sys.tables WHERE is_ms_shipped = 0;
                SELECT @sql += N'DELETE FROM ' + QUOTENAME(name) + N';' FROM sys.tables
                    WHERE is_ms_shipped = 0 AND name NOT IN (N'schema_version', N'audit_chain_head');
                SELECT @sql += N'DBCC CHECKIDENT (''' + OBJECT_NAME(object_id) + N''', RESEED, 0) WITH NO_INFOMSGS;'
                    FROM sys.identity_columns WHERE last_value IS NOT NULL AND OBJECTPROPERTY(object_id, 'IsMsShipped') = 0;
                SELECT @sql += N'ALTER TABLE ' + QUOTENAME(name) + N' WITH CHECK CHECK CONSTRAINT ALL;' FROM sys.tables WHERE is_ms_shipped = 0;
                EXEC sp_executesql @sql;
                UPDATE audit_chain_head SET last_id = 0;
                """;
            cmd.ExecuteNonQuery();
        }
        using var insert = conn.CreateCommand();
        insert.CommandText = "INSERT INTO role_permissions (role, permission) VALUES (@r, @p)";
        var r = insert.Parameters.Add("@r", System.Data.SqlDbType.NVarChar, 32);
        var p = insert.Parameters.Add("@p", System.Data.SqlDbType.NVarChar, 64);
        foreach (var (role, permission) in DefaultRolePermissions.Value)
        {
            r.Value = role;
            p.Value = permission;
            insert.ExecuteNonQuery();
        }
    }

    /// <summary>The role_permissions rows of a new database, read once from a new SQLite database.</summary>
    private static readonly Lazy<List<(string Role, string Permission)>> DefaultRolePermissions = new(() =>
    {
        var path = Path.Combine(Path.GetTempPath(), $"hemoiq_rp_{Guid.NewGuid():N}.db");
        var rows = new List<(string, string)>();
        try
        {
            using (new HemoIQ.Data.DatabaseService(path)) { }
            using var lite = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False");
            lite.Open();
            using var cmd = lite.CreateCommand();
            cmd.CommandText = "SELECT role, permission FROM role_permissions";
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) rows.Add((reader.GetString(0), reader.GetString(1)));
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }
        return rows;
    });

    /// <summary>Drops test databases (HemoIQTest_*) created longer ago than <paramref name="age"/>.</summary>
    public static void DropLeftovers(TimeSpan age)
    {
        var names = new List<string>();
        try
        {
            using var conn = OpenMaster();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT name FROM sys.databases WHERE name LIKE N'HemoIQTest[_]%' AND create_date < DATEADD(MINUTE, -@m, GETDATE())";
            cmd.Parameters.AddWithValue("@m", (int)age.TotalMinutes);
            using var r = cmd.ExecuteReader();
            while (r.Read()) names.Add(r.GetString(0));
        }
        catch (SqlException)
        {
            return;
        }
        foreach (var name in names) DropDatabase(name);
    }

    public static void DropDatabase(string name)
    {
        try
        {
            using var conn = OpenMaster();
            using var cmd = conn.CreateCommand();
            cmd.CommandTimeout = 120;
            cmd.CommandText = $@"
                IF DB_ID(N'{name}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{name}];
                END";
            cmd.ExecuteNonQuery();
        }
        catch (SqlException)
        {
            // Best effort: a leftover test database has a recognisable name.
        }
    }
}

/// <summary>A fact that runs only when SQL Server (LocalDB) is available; otherwise it is reported as skipped.</summary>
public sealed class SqlServerFactAttribute : FactAttribute
{
    /// <summary>Set (to 1) in CI's SQL Server step, where a missing server must fail the run instead of skipping.</summary>
    public const string RequireEnvironmentVariable = "HEMOIQ_TEST_REQUIRE_SQLSERVER";

    public SqlServerFactAttribute()
    {
        if (LocalDbServer.SkipReason is string reason &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable(RequireEnvironmentVariable)))
            Skip = reason;
    }
}

/// <summary>
/// A SQL Server database for one test. Creating a database on LocalDB takes seconds, so databases
/// are pooled: on dispose every table is emptied and identities reset to what a new database has
/// (the default role permissions are put back), and the next test gets it with the schema already
/// current. Pooled databases are dropped when the test process exits. A test that needs a database
/// without the HemoIQ schema passes <c>pooled: false</c>.
/// </summary>
public sealed class SqlServerTestDatabase : IDisposable
{
    private static readonly System.Collections.Concurrent.ConcurrentBag<string> Pool = new();
    private static readonly System.Collections.Concurrent.ConcurrentBag<string> Created = new();
    private static readonly Lazy<bool> ExitHook = new(() =>
    {
        // The exit hook has little time; databases a cut-short earlier run left behind go here.
        LocalDbServer.DropLeftovers(TimeSpan.FromHours(2));
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            foreach (var name in Created) LocalDbServer.DropDatabase(name);
        };
        return true;
    });

    private readonly bool _pooled;

    public SqlServerTestDatabase(bool pooled = true)
    {
        _pooled = pooled;
        if (pooled && Pool.TryTake(out var name))
        {
            Name = name;
            Reused = true;
            return;
        }
        Name = LocalDbServer.CreateDatabase();
        if (pooled)
        {
            _ = ExitHook.Value;
            Created.Add(Name);
        }
    }

    public string Name { get; }

    /// <summary>True when the database came from the pool (it already has the current schema).</summary>
    public bool Reused { get; }

    public DatabaseConnectionSettings Connection => LocalDbServer.Settings(Name);

    public void Dispose()
    {
        if (!_pooled)
        {
            LocalDbServer.DropDatabase(Name);
            return;
        }
        try
        {
            LocalDbServer.Reset(Name);
            Pool.Add(Name);
        }
        catch (SqlException)
        {
            // Not reusable; dropped at exit.
        }
    }
}

/// <summary>
/// A slow SQL Server fact (the whole antibody study, minutes): runs only where SQL Server tests are
/// required (CI's SQL Server step, HEMOIQ_TEST_REQUIRE_SQLSERVER=1), so the default local run stays fast.
/// </summary>
public sealed class SqlServerSlowFactAttribute : FactAttribute
{
    public SqlServerSlowFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(SqlServerFactAttribute.RequireEnvironmentVariable)))
            Skip = $"Slow SQL Server test: set {SqlServerFactAttribute.RequireEnvironmentVariable}=1 to run it.";
    }
}

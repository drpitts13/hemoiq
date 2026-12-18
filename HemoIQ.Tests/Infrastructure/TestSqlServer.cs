using HemoIQ.Data;
using Microsoft.Data.SqlClient;

namespace HemoIQ.Tests.Infrastructure;

/// <summary>
/// Runs the suite against SQL Server instead of SQLite when HEMOIQ_TEST_SQLSERVER names a server,
/// for example <c>(localdb)\MSSQLLocalDB</c>. Each <see cref="IsolatedDatabase"/> then gets its own
/// new database, dropped when the test ends, so tests stay independent as they are with SQLite.
/// Windows authentication is used. Never point this at a server that holds real data: the
/// databases it creates and drops are named hemoiq_test_*.
/// </summary>
public static class TestSqlServer
{
    public const string EnvironmentVariable = "HEMOIQ_TEST_SQLSERVER";
    public const string DatabasePrefix = "hemoiq_test_";

    public static string? Server => Environment.GetEnvironmentVariable(EnvironmentVariable);

    public static bool Enabled => !string.IsNullOrWhiteSpace(Server);

    private static string ConnectionString(string database) => new SqlConnectionStringBuilder
    {
        DataSource = Server,
        InitialCatalog = database,
        IntegratedSecurity = true,
        TrustServerCertificate = true,
    }.ConnectionString;

    private static int _cleanedUp;

    /// <summary>Creates an empty database and returns the target HemoIQ opens.</summary>
    public static (DatabaseTarget Target, string Name) CreateDatabase()
    {
        if (Interlocked.Exchange(ref _cleanedUp, 1) == 0)
            DropAbandonedDatabases();
        var name = DatabasePrefix + Guid.NewGuid().ToString("N");
        Exec($"CREATE DATABASE [{name}]");
        // What a production database should also use, so readers do not wait on writers.
        Exec($"ALTER DATABASE [{name}] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE");
        return (DatabaseTarget.ForSqlServer(ConnectionString(name)), name);
    }

    public static void DropDatabase(string name)
    {
        if (!name.StartsWith(DatabasePrefix, StringComparison.Ordinal))
            throw new ArgumentException("Only test databases are dropped.", nameof(name));
        SqlConnection.ClearAllPools();
        Exec($"IF DB_ID(N'{name}') IS NOT NULL BEGIN " +
             $"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END");
    }

    /// <summary>Test databases left behind by a run that was stopped, more than an hour old.</summary>
    private static void DropAbandonedDatabases()
    {
        var names = new List<string>();
        using (var conn = new SqlConnection(ConnectionString("master")))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT name FROM sys.databases WHERE name LIKE @p AND create_date < DATEADD(HOUR, -1, GETDATE())";
            cmd.Parameters.AddWithValue("@p", DatabasePrefix + "%");
            using var r = cmd.ExecuteReader();
            while (r.Read()) names.Add(r.GetString(0));
        }
        foreach (var n in names)
        {
            try { DropDatabase(n); } catch (SqlException) { /* in use by another run */ }
        }
    }

    private static void Exec(string sql)
    {
        using var conn = new SqlConnection(ConnectionString("master"));
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = 120;
        cmd.ExecuteNonQuery();
    }
}

using HemoIQ.Data;
using HemoIQ.Services;

namespace HemoIQ.Tests.Infrastructure;

/// <summary>
/// Creates a temporary database for stress/validation tests that must not alter shared seed data.
/// A SQLite file by default; with HEMOIQ_TEST_PROVIDER=sqlserver a SQL Server database on LocalDB
/// instead (see <see cref="LocalDbServer"/>), so the same tests run against both providers (#44).
/// </summary>
public sealed class IsolatedDatabase : IDisposable
{
    public string DbPath { get; }
    public DatabaseService Db { get; }
    public AntibodyAnalyzer Analyzer { get; }
    public ReportService Reports { get; }

    /// <summary>
    /// This database's own session: who it acts as. Tests in parallel each have their own, so
    /// changing the login here never affects another test.
    /// </summary>
    public SessionContext Session { get; } = new();

    /// <summary>The throwaway SQL Server database, when this run uses SQL Server.</summary>
    public SqlServerTestDatabase? SqlServer { get; }

    public IsolatedDatabase()
        : this(LocalDbServer.ProviderRequested)
    {
    }

    /// <param name="sqlServer">True for a throwaway SQL Server database, false for a SQLite file.</param>
    public IsolatedDatabase(bool sqlServer)
    {
        if (sqlServer)
        {
            SqlServer = new SqlServerTestDatabase();
            try
            {
                Db = new DatabaseService(SqlServer.Connection, Session);
            }
            catch
            {
                SqlServer.Dispose();
                throw;
            }
            DbPath = Db.DbPath;
        }
        else
        {
            DbPath = Path.Combine(Path.GetTempPath(), $"abpanels_test_{Guid.NewGuid():N}.db");
            Db = new DatabaseService(DbPath, Session);
        }
        Analyzer = new AntibodyAnalyzer(Db);
        Reports = new ReportService(Db);
    }

    /// <summary>Runs <paramref name="body"/> signed in as <paramref name="login"/>, then restores the previous login.</summary>
    public T As<T>(string login, Func<T> body) => Db.As(login, body);

    /// <inheritdoc cref="As{T}(string, Func{T})"/>
    public void As(string login, Action body) => Db.As(login, body);

    public void Dispose()
    {
        var artifacts = Db.ArtifactDirectory;
        Db.Dispose();
        if (SqlServer != null)
            SqlServer.Dispose();
        else
            try { File.Delete(DbPath); } catch { /* best effort cleanup */ }
        try
        {
            if (Directory.Exists(artifacts))
                Directory.Delete(artifacts, recursive: true);
        }
        catch { /* best effort cleanup */ }
    }
}

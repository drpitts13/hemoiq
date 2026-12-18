using HemoIQ.Data;
using HemoIQ.Services;

namespace HemoIQ.Tests.Infrastructure;

/// <summary>
/// Creates a temporary database for stress/validation tests that must not alter shared seed data:
/// a SQLite file, or a new SQL Server database when HEMOIQ_TEST_SQLSERVER is set (see
/// <see cref="TestSqlServer"/>).
/// </summary>
public sealed class IsolatedDatabase : IDisposable
{
    /// <summary>The SQLite file. On SQL Server, a path where no file exists.</summary>
    public string DbPath { get; }
    public DatabaseService Db { get; }
    public AntibodyAnalyzer Analyzer { get; }
    public ReportService Reports { get; }

    /// <summary>Set on SQL Server: opens another connection to the same database, as a second workstation would.</summary>
    public DatabaseTarget Target { get; }

    private readonly string? _sqlServerDatabase;

    public IsolatedDatabase()
    {
        DbPath = Path.Combine(Path.GetTempPath(), $"abpanels_test_{Guid.NewGuid():N}.db");
        if (TestSqlServer.Enabled)
        {
            var (target, name) = TestSqlServer.CreateDatabase();
            _sqlServerDatabase = name;
            Target = target;
        }
        else
        {
            Target = DatabaseTarget.ForSqlite(DbPath);
        }
        Db = new DatabaseService(Target);
        Analyzer = new AntibodyAnalyzer(Db);
        Reports = new ReportService(Db);
    }

    /// <summary>A second, independent connection to this database: another workstation.</summary>
    public DatabaseService OpenAnotherWorkstation() => new(Target);

    public void Dispose()
    {
        var artifacts = Db.ArtifactDirectory;
        Db.Dispose();
        if (_sqlServerDatabase != null)
            TestSqlServer.DropDatabase(_sqlServerDatabase);
        try { File.Delete(DbPath); } catch { /* best effort cleanup */ }
        try
        {
            if (Directory.Exists(artifacts))
                Directory.Delete(artifacts, recursive: true);
        }
        catch { /* best effort cleanup */ }
    }
}

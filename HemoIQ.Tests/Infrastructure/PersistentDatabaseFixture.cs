using HemoIQ.Data;
using HemoIQ.Services;

namespace HemoIQ.Tests.Infrastructure;

/// <summary>
/// Shared fixture that seeds a persistent SQLite database used across the test suite.
/// Data remains in TestData/seeded_hemoiq.db after tests complete.
/// </summary>
public class PersistentDatabaseFixture : IDisposable
{
    public string DbPath { get; }
    public DatabaseService Db { get; }
    public AntibodyAnalyzer Analyzer { get; }
    public ReportService Reports { get; }

    private readonly string? _sqlServerDatabase;

    public PersistentDatabaseFixture()
    {
        var testDataDir = Path.Combine(AppContext.BaseDirectory, "TestData");
        Directory.CreateDirectory(testDataDir);
        DbPath = Path.Combine(testDataDir, "seeded_hemoiq.db");
        if (TestSqlServer.Enabled)
        {
            // One seeded database for the run, dropped at the end.
            var (target, name) = TestSqlServer.CreateDatabase();
            _sqlServerDatabase = name;
            Db = new DatabaseService(target);
            TestDataSeeder.SeedInto(Db);
        }
        else
        {
            TestDataSeeder.EnsureSeeded(DbPath);
            Db = new DatabaseService(DbPath);
        }
        Analyzer = new AntibodyAnalyzer(Db);
        Reports = new ReportService(Db);
    }

    public void Dispose()
    {
        Db.Dispose();
        if (_sqlServerDatabase != null)
            TestSqlServer.DropDatabase(_sqlServerDatabase);
    }
}

[CollectionDefinition("PersistentDatabase")]
public class PersistentDatabaseCollection : ICollectionFixture<PersistentDatabaseFixture> { }

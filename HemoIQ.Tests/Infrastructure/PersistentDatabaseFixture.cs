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

    public PersistentDatabaseFixture()
    {
        var testDataDir = Path.Combine(AppContext.BaseDirectory, "TestData");
        Directory.CreateDirectory(testDataDir);
        DbPath = Path.Combine(testDataDir, "seeded_hemoiq.db");
        TestDataSeeder.EnsureSeeded(DbPath);
        Db = new DatabaseService(DbPath);
        Analyzer = new AntibodyAnalyzer(Db);
        Reports = new ReportService(Db);
    }

    public void Dispose() => Db.Dispose();
}

/// <summary>
/// The seeded database, and every test that changes the process-wide lab settings
/// (<see cref="AppSettings.Current"/>). Its tests never run in parallel with any other test:
/// the analyzer reads those settings, so a test toggling, say, DefaultMinRuleoutCount while the
/// antibody study analyzes in another thread changes the study's suspected and ruled-out sets
/// (the STUDY-B8-R04 persistence flake). <see cref="SettingsIsolationGuardTests"/> keeps it so.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class PersistentDatabaseCollection : ICollectionFixture<PersistentDatabaseFixture>
{
    public const string Name = "PersistentDatabase";
}

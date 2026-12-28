using System.Diagnostics;
using System.Globalization;
using HemoIQ.Data;
using HemoIQ.Services;
using HemoIQ.Validation.Study;
using Microsoft.Data.Sqlite;

namespace HemoIQ.Tests;

/// <summary>
/// The performance budgets (#48), in one place. Change a budget here only with a reason in the commit,
/// because the budget is what stops a slowdown from reaching a large laboratory database.
/// </summary>
public static class PerformanceBudgets
{
    /// <summary>Analysis of one case with three panels, after the analyzer has warmed up.</summary>
    public static readonly TimeSpan ThreePanelAnalysis = TimeSpan.FromSeconds(1);

    /// <summary>Building the Worklist (GetWorklistItems) on a database of <see cref="SeededSpecimens"/> specimens.</summary>
    public static readonly TimeSpan WorklistLoad = TimeSpan.FromSeconds(2);

    /// <summary>An investigation search (Search tab) on that database.</summary>
    public static readonly TimeSpan Search = TimeSpan.FromMilliseconds(500);

    /// <summary>Specimens in the seeded database: a large laboratory's history.</summary>
    public const int SeededSpecimens = 50_000;

    /// <summary>Open investigations among them (active, not yet identified); the rest are closed and reviewed.</summary>
    public const int OpenSpecimens = 200;

    /// <summary>Set to 1 to run the performance tests (CI does on pushes to main).</summary>
    public const string EnableVariable = "HEMOIQ_PERF_TESTS";
}

/// <summary>
/// A performance-budget test (#48): Category=Performance, skipped unless HEMOIQ_PERF_TESTS=1 so that timing is
/// measured on a quiet machine and not in the middle of the full parallel test run.
/// </summary>
public sealed class PerformanceFactAttribute : FactAttribute
{
    public PerformanceFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(PerformanceBudgets.EnableVariable) != "1")
            Skip = $"Performance budget test: set {PerformanceBudgets.EnableVariable}=1 to run it.";
    }
}

/// <summary>A temporary SQLite database seeded with <see cref="PerformanceBudgets.SeededSpecimens"/> specimens and their patients.</summary>
public sealed class SeededPerformanceDatabase : IDisposable
{
    private readonly Lazy<DatabaseService> _db;

    public string DbPath { get; } = Path.Combine(Path.GetTempPath(), $"hemoiq_perf_{Guid.NewGuid():N}.db");

    /// <summary>Seeded on first use, so a run that skips the performance tests seeds nothing.</summary>
    public DatabaseService Db => _db.Value;

    public SeededPerformanceDatabase() => _db = new Lazy<DatabaseService>(Seed);

    private DatabaseService Seed()
    {
        // Create the schema, then bulk-insert with plain SQL in one transaction (seeding is not what is measured).
        using (var schema = new DatabaseService(DbPath, new SessionContext()))
        {
            var panel = schema.AddPanel("Perf panel", "PERF-LOT", "V", 11, DateTime.Today.AddYears(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), true);
            foreach (var cell in schema.GetPanelCells(panel).Where(c => c.CellNumber != "AC"))
                schema.UpdatePanelCellAntigen(cell.Id, "E", int.Parse(cell.CellNumber, CultureInfo.InvariantCulture) <= 4 ? "+" : "-");
        }
        SqliteConnection.ClearAllPools();
        using (var conn = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            conn.Open();
            using var tx = conn.BeginTransaction();
            using var patient = conn.CreateCommand();
            patient.Transaction = tx;
            patient.CommandText = "INSERT INTO patients (mrn, name, date_of_birth, updated_at) VALUES ($mrn, $name, $dob, $at)";
            var pMrn = patient.Parameters.Add("$mrn", SqliteType.Text);
            var pName = patient.Parameters.Add("$name", SqliteType.Text);
            var pDob = patient.Parameters.Add("$dob", SqliteType.Text);
            patient.Parameters.AddWithValue("$at", "2026-01-01 00:00");
            for (var i = 0; i < PerformanceBudgets.SeededSpecimens / 2; i++)
            {
                pMrn.Value = $"MRN{i:D7}";
                pName.Value = $"PATIENT{i:D6}, TEST";
                pDob.Value = new DateTime(1940, 1, 1).AddDays(i % 25_000).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                patient.ExecuteNonQuery();
            }

            using var specimen = conn.CreateCommand();
            specimen.Transaction = tx;
            specimen.CommandText = @"INSERT INTO specimens (accession_number, type, expiration_date, created_date, is_active, mrn,
                    final_antibodies, identified_by, identified_at, reviewed_by, reviewed_at)
                VALUES ($acc, 'plasma', $exp, $created, $active, $mrn, $final, $by, $at, $rby, $rat)";
            var sAcc = specimen.Parameters.Add("$acc", SqliteType.Text);
            var sExp = specimen.Parameters.Add("$exp", SqliteType.Text);
            var sCreated = specimen.Parameters.Add("$created", SqliteType.Text);
            var sActive = specimen.Parameters.Add("$active", SqliteType.Integer);
            var sMrn = specimen.Parameters.Add("$mrn", SqliteType.Text);
            var sFinal = specimen.Parameters.Add("$final", SqliteType.Text);
            var sBy = specimen.Parameters.Add("$by", SqliteType.Text);
            var sAt = specimen.Parameters.Add("$at", SqliteType.Text);
            var sRby = specimen.Parameters.Add("$rby", SqliteType.Text);
            var sRat = specimen.Parameters.Add("$rat", SqliteType.Text);
            var start = DateTime.Today.AddYears(-8);
            for (var i = 0; i < PerformanceBudgets.SeededSpecimens; i++)
            {
                var open = i >= PerformanceBudgets.SeededSpecimens - PerformanceBudgets.OpenSpecimens;
                var created = open ? DateTime.Today.AddDays(-(i % 3)) : start.AddMinutes(i * 80);
                sAcc.Value = $"P{i:D7}";
                sExp.Value = created.AddDays(3).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                sCreated.Value = created.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                sActive.Value = open ? 1 : 0;
                sMrn.Value = $"MRN{i / 2:D7}";
                object final = open ? DBNull.Value : i % 10 == 0 ? "anti-E" : i % 17 == 0 ? "anti-K; anti-Fya" : "No antibody identified";
                sFinal.Value = final;
                sBy.Value = open ? DBNull.Value : "TE";
                sAt.Value = open ? DBNull.Value : created.AddHours(4).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                sRby.Value = open ? DBNull.Value : "SU";
                sRat.Value = open ? DBNull.Value : created.AddHours(8).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                specimen.ExecuteNonQuery();
            }
            tx.Commit();
        }
        SqliteConnection.ClearAllPools();
        var db = new DatabaseService(DbPath, new SessionContext());
        // The open investigations have a panel attached, as on a real bench.
        var panelId = db.GetAllPanels().Single(p => p.Name == "Perf panel").PanelId;
        db.RunInTransaction(() =>
        {
            for (var i = PerformanceBudgets.SeededSpecimens - PerformanceBudgets.OpenSpecimens; i < PerformanceBudgets.SeededSpecimens; i++)
                db.LinkSpecimenPanel($"P{i:D7}", panelId);
        });
        return db;
    }

    public void Dispose()
    {
        if (_db.IsValueCreated) _db.Value.Dispose();
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            if (File.Exists(DbPath + suffix)) File.Delete(DbPath + suffix);
    }
}

[CollectionDefinition("PerformanceBudget", DisableParallelization = true)]
public sealed class PerformanceBudgetCollection : ICollectionFixture<SeededPerformanceDatabase>
{
}

[Collection("PerformanceBudget")]
[Trait("Category", "Performance")]
public class PerformanceBudgetTests
{
    private readonly SeededPerformanceDatabase _seeded;

    public PerformanceBudgetTests(SeededPerformanceDatabase seeded) => _seeded = seeded;

    /// <summary>Best of five, so one stray pause on a shared CI runner does not fail the budget.</summary>
    private static TimeSpan BestOf(int runs, Action body)
    {
        var best = TimeSpan.MaxValue;
        for (var i = 0; i < runs; i++)
        {
            var sw = Stopwatch.StartNew();
            body();
            sw.Stop();
            if (sw.Elapsed < best) best = sw.Elapsed;
        }
        return best;
    }

    [PerformanceFact]
    public void ThreePanelCase_IsAnalyzedWithinBudget()
    {
        var scenario = StudyScenarios.All.First(s => s.Panels.Length == 3);
        var warmUp = StudyScenarios.All.First(s => s.Panels.Length == 1);
        using var db = new DatabaseService(":memory:", new SessionContext());
        AntibodyStudyRunner.BuildDatabase(db, new[] { scenario, warmUp });
        var analyzer = new AntibodyAnalyzer(db);
        analyzer.AnalyzeSpecimen(AntibodyStudyRunner.SpecimenId(warmUp), updateDb: false);
        var elapsed = BestOf(5, () => analyzer.AnalyzeSpecimen(AntibodyStudyRunner.SpecimenId(scenario), updateDb: false));
        Assert.True(elapsed < PerformanceBudgets.ThreePanelAnalysis,
            $"Analysis of {scenario.Id} ({string.Join(" ", scenario.Panels)}) took {elapsed.TotalMilliseconds:0} ms; budget {PerformanceBudgets.ThreePanelAnalysis.TotalMilliseconds:0} ms.");
    }

    [PerformanceFact]
    public void Worklist_Loads50000Specimens_WithinBudget()
    {
        Assert.Equal(PerformanceBudgets.SeededSpecimens, _seeded.Db.GetAllSpecimens().Count);
        List<Models.WorklistItem> items = new();
        var elapsed = BestOf(5, () => items = _seeded.Db.GetWorklistItems(14));
        Assert.True(items.Count >= PerformanceBudgets.OpenSpecimens / 2, $"Only {items.Count} worklist item(s)");
        Assert.True(elapsed < PerformanceBudgets.WorklistLoad,
            $"The Worklist took {elapsed.TotalMilliseconds:0} ms for {PerformanceBudgets.SeededSpecimens:N0} specimens; budget {PerformanceBudgets.WorklistLoad.TotalMilliseconds:0} ms.");
    }

    [PerformanceFact]
    public void Search_FindsAPatient_WithinBudget()
    {
        List<InvestigationSearchRow> rows = new();
        var elapsed = BestOf(5, () => rows = InvestigationSearch.Search(_seeded.Db, "MRN0012345"));
        Assert.Equal(2, rows.Count);
        Assert.True(elapsed < PerformanceBudgets.Search,
            $"Search took {elapsed.TotalMilliseconds:0} ms over {PerformanceBudgets.SeededSpecimens:N0} specimens; budget {PerformanceBudgets.Search.TotalMilliseconds:0} ms.");
    }
}

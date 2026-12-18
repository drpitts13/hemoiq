using System.Text.Json;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;

namespace HemoIQ.Tests;

/// <summary>
/// Tools â†’ Move Database to SQL Server (<see cref="SqlServerMigration"/>): a workstation's SQLite file,
/// filled by every seeder HemoIQ has, is moved into an empty SQL Server database on the test server
/// (<c>HEMOIQ_TEST_SQLSERVER</c>) and compared with the original.
/// </summary>
[Collection("PersistentDatabase")]
public class SqlServerMigrationTests
{
    /// <summary>A SQLite file and an empty SQL Server database, both removed afterwards.</summary>
    private sealed class MoveFixture : IDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "hemoiq_move_" + Guid.NewGuid().ToString("N"));
        public string SqlitePath => Path.Combine(Directory, "hemoiq.db");
        public DatabaseTarget Target { get; }
        private readonly string _name;

        public MoveFixture()
        {
            System.IO.Directory.CreateDirectory(Directory);
            (Target, _name) = TestSqlServer.CreateDatabase();
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            TestSqlServer.DropDatabase(_name);
            try { System.IO.Directory.Delete(Directory, recursive: true); } catch (IOException) { }
        }

        public long Count(string table)
        {
            using var conn = new SqlConnection(Target.ConnectionString);
            conn.Open();
            using var cmd = new SqlCommand($"IF OBJECT_ID(N'{table}') IS NULL SELECT CAST(-1 AS BIGINT) ELSE SELECT COUNT_BIG(*) FROM [{table}]", conn);
            return Convert.ToInt64(cmd.ExecuteScalar());
        }
    }

    /// <summary>Everything a busy laboratory database holds: investigations, analyses, an import with its file, users.</summary>
    private static int FillLikeALab(DatabaseService db, string artifactSource)
    {
        var analyzer = new AntibodyAnalyzer(db);
        TestDataSeeder.SeedInto(db);
        ClinicalDataSeeder.SeedIfNeeded(db, analyzer);
        DemoDataSeeder.SeedIfNeeded(db);
        DemoDataSeeder.AnalyzeIfNeverAnalyzed(db, analyzer);
        E2EWorkflowSeeder.SeedIfNeeded(db, analyzer);

        File.WriteAllText(artifactSource, "Cell,D,C,c,K,k\n1,+,-,+,0,+\n");
        var parsed = PanelCsvService.Import(artifactSource);
        var imported = new LabPanelImportService(db).Import(parsed, new LabPanelImportRequest
        {
            Name = "Moved lab lot",
            LotNumber = "MOVE-1",
            Vendor = "Local lab",
            NumCells = 1,
            StartCell = 1,
        });

        db.SavePatient(new Patient { Mrn = "MRN-MOVE", Name = "Moved, Patient", Sex = "F" });
        db.SaveUser(new AppUser { Login = AccessControl.CurrentLogin, Initials = "ADM", Name = "Admin", Role = UserRole.Administrator });
        db.SaveUser(new AppUser { Login = "tech.move", Initials = "TM", Name = "Tech", Role = UserRole.Technologist });
        return imported.PanelId;
    }

    /// <summary>What the analysis of a specimen concluded, for comparing the two databases.</summary>
    private static string Conclusions(AnalysisResult r) => JsonSerializer.Serialize(new
    {
        ruledOut = r.RuledOut.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key}={k.Value}"),
        suspected = r.Suspected.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key}={k.Value:0.######}"),
        patterns = r.PatternMatches.Count,
        r.Suggestions,
        r.UntypedClinicallySignificant,
    });

    [SqlServerFact]
    public void Move_CopiesEveryTable_KeepsEveryId_AndGivesTheSameAnalyses()
    {
        using var fx = new MoveFixture();
        int importedPanelId;
        Dictionary<string, string> before;
        List<string> accessions;
        int auditBefore, maxPanelId;
        using (var src = new DatabaseService(fx.SqlitePath))
        {
            importedPanelId = FillLikeALab(src, Path.Combine(fx.Directory, "lab-lot.csv"));
            accessions = src.GetAllSpecimens().Select(s => s.AccessionNumber).OrderBy(a => a, StringComparer.Ordinal).ToList();
            var analyzer = new AntibodyAnalyzer(src);
            before = accessions.ToDictionary(a => a, a => Conclusions(analyzer.AnalyzeSpecimen(a, updateDb: false)));
            auditBefore = src.GetAuditEvents(int.MaxValue).Count;
            maxPanelId = src.GetAllPanels().Max(p => p.PanelId);
        }
        Assert.True(accessions.Count > 10, "the seeders should give a realistic number of investigations");

        var lines = new List<string>();
        var report = SqlServerMigration.Run(fx.SqlitePath, fx.Target, commit: true,
            labSettingsJson: SettingsService.LabWideJson(AppSettings.Current), operatorLogin: "it.admin",
            progress: new SynchronousProgress(lines.Add));

        Assert.True(report.Committed);
        Assert.Contains("Done.", lines);
        Assert.True(File.Exists(report.BackupPath), "the SQLite file is backed up before the move");
        Assert.True(File.Exists(fx.SqlitePath), "the original SQLite file is left in place");
        foreach (var table in new[] { "specimens", "panels", "panel_cells", "panel_runs", "reactions", "rules",
                     "patients", "users", "audit_events", "analysis_snapshots", "specimen_panels" })
            Assert.Contains(report.Tables, t => t.Table == table && t.Rows > 0);
        foreach (var (table, rows) in report.Tables)
            Assert.Equal(rows + (table == "audit_events" ? 1 : 0), fx.Count(table));
        Assert.Equal(1, report.ArtifactsStored);
        Assert.Empty(report.ArtifactsMissing);
        Assert.True(report.LabSettingsCopied);

        using var moved = new DatabaseService(fx.Target);
        Assert.Equal(accessions, moved.GetAllSpecimens().Select(s => s.AccessionNumber).OrderBy(a => a, StringComparer.Ordinal));
        var movedAnalyzer = new AntibodyAnalyzer(moved);
        foreach (var a in accessions)
            Assert.Equal(before[a], Conclusions(movedAnalyzer.AnalyzeSpecimen(a, updateDb: false)));

        // The whole audit trail came along, plus one entry recording the move.
        Assert.Equal(auditBefore + 1, moved.GetAuditEvents(int.MaxValue).Count);
        var move = Assert.Single(moved.GetAuditEventsByAction("migrate_database"));
        Assert.Equal("it.admin", move.Operator);

        // The import source file is in the database and verifies from any workstation.
        var panel = moved.GetPanel(importedPanelId)!;
        Assert.StartsWith(ImportArtifactReference.Prefix, panel.SourceArtifactPath);
        Assert.Equal(ArtifactIntegrity.Present, ImportArtifactInspector.Inspect(panel, moved).Status);

        // Lab-wide Preferences are shared, and users and roles still apply.
        Assert.NotNull(moved.GetSharedSettings());
        Assert.True(AccessControl.Can(moved, Permission.MoveDatabase));
        Assert.Contains(moved.GetUsers(), u => u.Login == "tech.move" && u.Role == UserRole.Technologist);

        // New records continue after the moved ids instead of colliding with them.
        var newPanel = moved.AddPanel("After the move", "NEW-1", "Local lab", 1, null, includeAc: false);
        Assert.True(newPanel > maxPanelId);
    }

    [SqlServerFact]
    public void TestMove_ChecksEverything_AndSavesNothing()
    {
        using var fx = new MoveFixture();
        using (var src = new DatabaseService(fx.SqlitePath))
            FillLikeALab(src, Path.Combine(fx.Directory, "lab-lot.csv"));

        var report = SqlServerMigration.Run(fx.SqlitePath, fx.Target, commit: false,
            labSettingsJson: SettingsService.LabWideJson(AppSettings.Current));

        Assert.False(report.Committed);
        Assert.Null(report.BackupPath);
        Assert.Contains("Nothing was saved", report.ToText());
        Assert.True(report.TotalRows > 0);
        Assert.Equal(0, fx.Count("specimens"));
        Assert.Equal(0, fx.Count("audit_events"));
        Assert.Equal(0, fx.Count("import_artifacts"));
        Assert.Equal(0, fx.Count("lab_settings"));
        Assert.Empty(Directory.GetFiles(fx.Directory, "*before-sqlserver*"));

        // A test leaves the database ready for the real move.
        var real = SqlServerMigration.Run(fx.SqlitePath, fx.Target, commit: true);
        Assert.Equal(report.TotalRows, real.TotalRows);
    }

    [SqlServerFact]
    public void Move_IntoADatabaseWithHemoIQData_IsRefused_AndChangesNothing()
    {
        using var fx = new MoveFixture();
        using (var src = new DatabaseService(fx.SqlitePath))
            TestDataSeeder.SeedInto(src);
        SqlServerMigration.Run(fx.SqlitePath, fx.Target, commit: true);
        var specimens = fx.Count("specimens");
        var audit = fx.Count("audit_events");

        var ex = Assert.Throws<InvalidOperationException>(() =>
            SqlServerMigration.Run(fx.SqlitePath, fx.Target, commit: true));
        Assert.Contains("already holds HemoIQ data", ex.Message);
        Assert.Contains("specimens", ex.Message);
        Assert.Equal(specimens, fx.Count("specimens"));
        Assert.Equal(audit, fx.Count("audit_events"));
        Assert.Single(Directory.GetFiles(fx.Directory, "*before-sqlserver*")); // the refused move made no second backup
    }

    [SqlServerFact]
    public void Move_RefusesRowsThatPointAtMissingRecords()
    {
        using var fx = new MoveFixture();
        using (var src = new DatabaseService(fx.SqlitePath))
            TestDataSeeder.SeedInto(src);
        using (var raw = new SqliteConnection($"Data Source={fx.SqlitePath};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            // As early HemoIQ versions could leave behind, before foreign keys were enforced.
            cmd.CommandText = "PRAGMA foreign_keys = OFF; INSERT INTO specimen_ruleouts (specimen_id, antibody) VALUES ('NO-SUCH-SPECIMEN', 'K')";
            cmd.ExecuteNonQuery();
        }

        var ex = Assert.Throws<InvalidOperationException>(() =>
            SqlServerMigration.Run(fx.SqlitePath, fx.Target, commit: true));
        Assert.Contains("refer to records that no longer exist", ex.Message);
        Assert.Contains("specimen_ruleouts", ex.Message);
        Assert.True(fx.Count("specimens") <= 0, "nothing is copied");
    }

    [SqlServerFact]
    public void Move_NamesTheRowAndField_SqlServerCannotStore_AndSavesNothing()
    {
        using var fx = new MoveFixture();
        using (var src = new DatabaseService(fx.SqlitePath))
            TestDataSeeder.SeedInto(src);
        var longAccession = new string('A', 250);
        using (var raw = new SqliteConnection($"Data Source={fx.SqlitePath};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = "INSERT INTO specimens (accession_number, created_date) VALUES ($a, '2026-01-01')";
            cmd.Parameters.AddWithValue("$a", longAccession);
            cmd.ExecuteNonQuery();
        }

        var ex = Assert.Throws<InvalidOperationException>(() =>
            SqlServerMigration.Run(fx.SqlitePath, fx.Target, commit: true));
        Assert.Contains("of specimens, column accession_number", ex.Message);
        Assert.Contains("more than the 200 allowed", ex.Message);
        Assert.Equal(0, fx.Count("specimens"));
        Assert.Equal(0, fx.Count("panels"));
    }

    [SqlServerFact]
    public void Move_ListsAMissingImportFile_AndStillMovesThePanel()
    {
        using var fx = new MoveFixture();
        int panelId;
        string originalPath;
        using (var src = new DatabaseService(fx.SqlitePath))
        {
            panelId = FillLikeALab(src, Path.Combine(fx.Directory, "lab-lot.csv"));
            originalPath = src.GetPanel(panelId)!.SourceArtifactPath!;
        }
        File.Delete(originalPath);

        var report = SqlServerMigration.Run(fx.SqlitePath, fx.Target, commit: true);

        Assert.Equal(0, report.ArtifactsStored);
        var missing = Assert.Single(report.ArtifactsMissing);
        Assert.Contains("Moved lab lot", missing);
        Assert.Contains("not found", missing);
        using var moved = new DatabaseService(fx.Target);
        var panel = moved.GetPanel(panelId)!;
        Assert.Equal(originalPath, panel.SourceArtifactPath);
        Assert.Equal(ArtifactIntegrity.Missing, ImportArtifactInspector.Inspect(panel, moved).Status);
    }

    [SqlServerFact]
    public void CommandLine_TestsAndMoves_WritesAReport_AndReturnsTheExitCode()
    {
        using var fx = new MoveFixture();
        using (var src = new DatabaseService(fx.SqlitePath))
            TestDataSeeder.SeedInto(src);
        var saved = AppSettings.Current;
        try
        {
            var reportPath = Path.Combine(fx.Directory, "test-report.txt");
            var output = new StringWriter();
            var code = MoveToSqlServerCommand.Run(new[]
            {
                MoveToSqlServerCommand.Switch, fx.Target.ConnectionString!, "--from", fx.SqlitePath,
                "--test", "--report", reportPath,
            }, output);
            Assert.Equal(0, code);
            Assert.Contains("Test move completed", File.ReadAllText(reportPath));
            Assert.Equal(0, fx.Count("specimens"));

            code = MoveToSqlServerCommand.Run(new[]
            {
                MoveToSqlServerCommand.Switch, fx.Target.ConnectionString!, "--from", fx.SqlitePath,
            }, new StringWriter());
            Assert.Equal(0, code);
            Assert.True(fx.Count("specimens") > 0);
            Assert.Single(Directory.GetFiles(fx.Directory, "HemoIQ-move-to-sqlserver-*.txt"));

            // A second move is refused: exit code 1 and the reason in the report.
            var again = new StringWriter();
            Assert.Equal(1, MoveToSqlServerCommand.Run(new[]
            {
                MoveToSqlServerCommand.Switch, fx.Target.ConnectionString!, "--from", fx.SqlitePath,
                "--report", Path.Combine(fx.Directory, "again.txt"),
            }, again));
            Assert.Contains("already holds HemoIQ data", again.ToString());
        }
        finally
        {
            AppSettings.Current = saved;
        }
    }

    [SqlServerFact]
    public void CommandLine_RefusesSomeoneWhoIsNotAnAdministrator()
    {
        using var fx = new MoveFixture();
        using (var src = new DatabaseService(fx.SqlitePath))
        {
            TestDataSeeder.SeedInto(src);
            src.SaveUser(new AppUser { Login = AccessControl.CurrentLogin, Initials = "ADM", Role = UserRole.Administrator });
            src.SaveUser(new AppUser { Login = "tech.only", Initials = "TO", Role = UserRole.Technologist });
        }
        var login = AccessControl.CurrentLogin;
        try
        {
            AccessControl.CurrentLogin = "tech.only";
            var output = new StringWriter();
            Assert.Equal(1, MoveToSqlServerCommand.Run(new[]
            {
                MoveToSqlServerCommand.Switch, fx.Target.ConnectionString!, "--from", fx.SqlitePath,
                "--report", Path.Combine(fx.Directory, "r.txt"),
            }, output));
            Assert.Contains("cannot move the database to SQL Server", output.ToString());
            Assert.True(fx.Count("specimens") <= 0);
        }
        finally
        {
            AccessControl.CurrentLogin = login;
        }
    }

    [Fact]
    public void CommandLine_WithoutAConnectionString_OrTestingAndSwitching_IsAUsageError()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hemoiq_move_args_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var report = Path.Combine(dir, "r.txt");
            var output = new StringWriter();
            Assert.Equal(2, MoveToSqlServerCommand.Run(new[] { MoveToSqlServerCommand.Switch, "--report", report }, output));
            Assert.Contains("Give the SQL Server connection string", output.ToString());
            Assert.Equal(2, MoveToSqlServerCommand.Run(new[]
            {
                MoveToSqlServerCommand.Switch, "Server=x;Database=y;Integrated Security=True",
                "--test", "--use-on-this-workstation", "--report", report,
            }, new StringWriter()));
            Assert.False(MoveToSqlServerCommand.Requested(new[] { "--write-manual" }));
            Assert.True(MoveToSqlServerCommand.Requested(new[] { "--MOVE-TO-SQLSERVER", "x" }));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Move_ToASqliteTarget_IsRejected()
    {
        Assert.Throws<ArgumentException>(() =>
            SqlServerMigration.Run("x.db", DatabaseTarget.ForSqlite("y.db"), commit: false));
    }

    [Fact]
    public void Dialog_BuildsAnEncryptedWindowsAuthenticationConnection()
    {
        var cs = new SqlConnectionStringBuilder(
            HemoIQ.Views.Dialogs.MoveToSqlServerDialog.BuildConnectionString(" bloodbank-sql\\LAB ", " HemoIQ ", false));
        Assert.Equal("bloodbank-sql\\LAB", cs.DataSource);
        Assert.Equal("HemoIQ", cs.InitialCatalog);
        Assert.True(cs.IntegratedSecurity);
        Assert.Equal(SqlConnectionEncryptOption.Mandatory, cs.Encrypt);
        Assert.False(cs.TrustServerCertificate);
    }

    /// <summary>Progress that reports on the calling thread, so the test sees every line before Run returns.</summary>
    private sealed class SynchronousProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}

using HemoIQ.Data;
using HemoIQ.Data.Providers;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// The SQL Server provider's pieces that need no server (#44): the SQL translation, the migration
/// lists in lockstep, the connection settings and their storage. Runs in the default test run.
/// </summary>
public class SqlServerDialectTests
{
    [Fact]
    public void Migration_lists_are_in_lockstep()
    {
        Assert.Equal(
            DatabaseService.Migrations.Select(m => (m.Number, m.Description)),
            DatabaseService.SqlServerMigrations.Select(m => (m.Number, m.Description)));
    }

    [Theory]
    [InlineData("SELECT * FROM t WHERE a = $a AND b = $b2", "SELECT * FROM t WHERE a = @a AND b = @b2")]
    [InlineData("SELECT last_insert_rowid()", "SELECT CAST(@@IDENTITY AS BIGINT)")]
    [InlineData("SELECT length(x) FROM t", "SELECT LEN(x) FROM t")]
    [InlineData("SELECT x FROM t ORDER BY x LIMIT 5", "SELECT x FROM t ORDER BY x OFFSET 0 ROWS FETCH NEXT 5 ROWS ONLY")]
    [InlineData("SELECT x FROM t WHERE y = 'it''s $notparam'", "SELECT x FROM t WHERE y = 'it''s $notparam'")]
    public void Translates_sqlite_spellings(string sqlite, string expected)
    {
        Assert.Equal(expected, Normalize(SqlServerSql.Translate(sqlite)));
    }

    [Fact]
    public void Limit_without_order_by_gets_a_neutral_order()
    {
        var sql = SqlServerSql.Translate("SELECT x FROM t LIMIT 1");
        Assert.Contains("ORDER BY (SELECT NULL)", sql);
        Assert.Contains("FETCH NEXT 1 ROWS ONLY", sql);
    }

    [Fact]
    public void Case_insensitive_collation_is_translated()
    {
        Assert.Contains(SqlServerSql.CaseInsensitiveCollation, SqlServerSql.Translate("SELECT 1 FROM t WHERE a = $a COLLATE NOCASE"));
    }

    [Theory]
    [InlineData("PRAGMA user_version")]
    [InlineData("INSERT OR IGNORE INTO t (a) VALUES (1)")]
    [InlineData("INSERT INTO t (a) VALUES (1) ON CONFLICT(a) DO NOTHING")]
    [InlineData("SELECT name FROM sqlite_master")]
    [InlineData("ATTACH DATABASE 'x' AS archive")]
    public void Refuses_sqlite_only_statements(string sql)
    {
        Assert.Throws<NotSupportedException>(() => SqlServerSql.Translate(sql));
    }

    [Fact]
    public void Default_connection_is_the_sqlite_file()
    {
        var s = DatabaseConnectionStore.Load(Path.Combine(TestDataRoot.Path, $"missing_{Guid.NewGuid():N}.json"));
        Assert.False(s.IsSqlServer);
        Assert.Null(s.Validate());
        Assert.Null(DatabaseConnectionStore.MachineFilePath); // tests never read %ProgramData%
    }

    [Fact]
    public void Settings_round_trip_and_never_store_the_password_in_plain_text()
    {
        var path = Path.Combine(TestDataRoot.Path, $"database_{Guid.NewGuid():N}.json");
        var s = new DatabaseConnectionSettings
        {
            Provider = DatabaseProviderKind.SqlServer,
            Server = @"LABSQL01\HEMOIQ",
            Database = "HemoIQ",
            Authentication = SqlServerAuthentication.SqlLogin,
            UserName = "hemoiq_app",
            ProtectedPassword = DatabaseConnectionSettings.ProtectPassword("Pa55-word!"),
        };
        DatabaseConnectionStore.Save(s, path);
        var text = File.ReadAllText(path);
        Assert.DoesNotContain("Pa55-word!", text);
        Assert.Contains("SqlServer", text);

        var back = DatabaseConnectionStore.Load(path);
        Assert.True(back.IsSqlServer);
        Assert.Equal(@"LABSQL01\HEMOIQ", back.Server);
        Assert.Equal(SqlServerAuthentication.SqlLogin, back.Authentication);
        Assert.Contains("Password=Pa55-word!", back.BuildSqlServerConnectionString());
        Assert.Contains("Application Name=HemoIQ", back.BuildSqlServerConnectionString());
        Assert.DoesNotContain("Pa55", back.DisplayName);
    }

    [Theory]
    [InlineData("", "HemoIQ", "SQL Server name")]
    [InlineData("srv", "", "database name")]
    [InlineData("srv", "bad]name", "brackets")]
    public void Validation_names_the_problem(string server, string database, string expected)
    {
        var s = new DatabaseConnectionSettings { Provider = DatabaseProviderKind.SqlServer, Server = server, Database = database };
        Assert.Contains(expected, s.Validate());
    }

    [Fact]
    public void Windows_authentication_stores_no_secret()
    {
        var s = new DatabaseConnectionSettings { Provider = DatabaseProviderKind.SqlServer, Server = "srv", Database = "HemoIQ" };
        Assert.Null(s.Validate());
        var cs = s.BuildSqlServerConnectionString();
        Assert.Contains("Integrated Security=True", cs);
        Assert.DoesNotContain("Password", cs);
    }

    [Fact]
    public void Sqlite_database_reports_its_provider_and_keeps_its_backups()
    {
        using var iso = new IsolatedDatabase(sqlServer: false);
        Assert.False(iso.Db.IsSqlServer);
        Assert.Equal(DatabaseService.LatestSchemaVersion, iso.Db.SchemaVersion);
        Assert.DoesNotContain("database administrator", BackupService.Status(iso.Db, Models.LabSettings.CreateDefault(), DateTime.UtcNow).Text);
    }

    [Fact]
    public void Sqlite_row_versions_increase_on_every_update()
    {
        using var iso = new IsolatedDatabase(sqlServer: false);
        iso.Db.AddSpecimen("RV-1", "serum", null, createdDate: "2026-06-01");
        var v0 = iso.Db.GetSpecimen("RV-1")!.RowVersion;
        iso.Db.UpdateSpecimenMrn("RV-1", "MRN-RV");
        var v1 = iso.Db.GetSpecimen("RV-1")!.RowVersion;
        Assert.True(v1 > v0);
        Assert.Throws<ConcurrencyConflictException>(() =>
            iso.Db.SetSpecimenFinalCall("RV-1", "anti-K", null, "AB", expectedRowVersion: v0));
        Assert.Null(iso.Db.GetSpecimen("RV-1")!.FinalAntibodies);
        iso.Db.SetSpecimenFinalCall("RV-1", "anti-K", null, "AB", expectedRowVersion: v1);
        Assert.Equal("anti-K", iso.Db.GetSpecimen("RV-1")!.FinalAntibodies);
    }

    [Fact]
    public void Sqlite_panel_edit_from_a_stale_copy_is_refused()
    {
        using var iso = new IsolatedDatabase(sqlServer: false);
        var panelId = iso.Db.AddPanel("RV Panel", "LOT", "V", 2, null, false);
        var stale = iso.Db.GetPanelCells(panelId);
        iso.Db.UpdatePanelCellAntigen(stale[0].Id, "E", "+");
        stale[0].Antigens["C"] = "+";
        var ex = Assert.Throws<ConcurrencyConflictException>(() => iso.Db.SavePanelCellEdits(panelId, stale));
        Assert.Contains(stale[0].CellNumber, ex.Message);
        Assert.Equal("+", iso.Db.GetPanelCells(panelId)[0].Antigens["E"]);
    }

    private static string Normalize(string sql) => System.Text.RegularExpressions.Regex.Replace(sql.Trim(), @"\s+", " ");
}

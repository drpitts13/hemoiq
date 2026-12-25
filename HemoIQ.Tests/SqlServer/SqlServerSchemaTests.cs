using HemoIQ.Data;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests.SqlServer;

/// <summary>The SQL Server schema matches the SQLite schema (#44).</summary>
[Trait("Category", LocalDbServer.Category)]
public class SqlServerSchemaTests
{
    [SqlServerFact]
    public void Fresh_database_reaches_the_current_schema_version()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        Assert.True(t.Db.IsSqlServer);
        Assert.Equal(DatabaseService.LatestSchemaVersion, t.Db.SchemaVersion);
    }

    [SqlServerFact]
    public void Tables_and_columns_match_sqlite()
    {
        using var lite = new IsolatedDatabase(sqlServer: false);
        using var server = new IsolatedDatabase(sqlServer: true);
        var liteTables = lite.Db.GetTableNames().OrderBy(n => n, StringComparer.Ordinal).ToList();
        var serverTables = server.Db.GetTableNames()
            .Where(n => !DatabaseService.SqlServerOnlyTables.Contains(n))
            .OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.Equal(liteTables, serverTables);
        foreach (var table in liteTables)
            Assert.Equal(
                lite.Db.GetTableColumns(table).OrderBy(c => c, StringComparer.Ordinal),
                server.Db.GetTableColumns(table).OrderBy(c => c, StringComparer.Ordinal));
    }

    [SqlServerFact]
    public void Reopening_an_upgraded_database_applies_nothing()
    {
        using var t = new IsolatedDatabase(sqlServer: true);
        using var again = new DatabaseService(t.SqlServer!.Connection);
        Assert.Equal(DatabaseService.LatestSchemaVersion, again.SchemaVersion);
    }
}

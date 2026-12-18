namespace HemoIQ.Tests.Infrastructure;

/// <summary>A test that needs SQL Server. Skipped unless HEMOIQ_TEST_SQLSERVER names a server (see <see cref="TestSqlServer"/>).</summary>
public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (!TestSqlServer.Enabled)
            Skip = $"Needs SQL Server. Set {TestSqlServer.EnvironmentVariable}, for example to (localdb)\\MSSQLLocalDB.";
    }
}

/// <summary>
/// A test of the local SQLite file itself (raw file access, archives, VACUUM). Skipped when the
/// suite runs against SQL Server, which has no such file.
/// </summary>
public sealed class SqliteOnlyFactAttribute : FactAttribute
{
    public SqliteOnlyFactAttribute()
    {
        if (TestSqlServer.Enabled)
            Skip = "Tests the local SQLite file; not applicable to SQL Server.";
    }
}

/// <summary><see cref="SqliteOnlyFactAttribute"/> for theories.</summary>
public sealed class SqliteOnlyTheoryAttribute : TheoryAttribute
{
    public SqliteOnlyTheoryAttribute()
    {
        if (TestSqlServer.Enabled)
            Skip = "Tests the local SQLite file; not applicable to SQL Server.";
    }
}

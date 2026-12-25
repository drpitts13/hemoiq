using System;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace HemoIQ.Data.Providers
{
    /// <summary>The result of Test connection in Database Connection (#44).</summary>
    public sealed record SqlServerTestResult(bool Success, string Message);

    /// <summary>
    /// Test connection (#44): signs in to the server with the settings as entered, without creating
    /// anything, and reports the server version, whether the database exists, its HemoIQ schema
    /// version, and whether read committed snapshot is on (recommended).
    /// </summary>
    public static class SqlServerConnectionTest
    {
        public static SqlServerTestResult Run(DatabaseConnectionSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            if (!settings.IsSqlServer) return new SqlServerTestResult(true, "SQLite: the local database file needs no connection test.");
            if (settings.Validate() is string problem) return new SqlServerTestResult(false, problem);
            try
            {
                using var conn = new SqlConnection(settings.BuildSqlServerConnectionString("master"));
                conn.Open();
                string version;
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT CAST(SERVERPROPERTY('ProductVersion') AS NVARCHAR(64)) + N' ' + CAST(SERVERPROPERTY('Edition') AS NVARCHAR(128))";
                    version = Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) ?? "";
                }
                bool? rcsi = null;
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT is_read_committed_snapshot_on FROM sys.databases WHERE name = @db";
                    cmd.Parameters.AddWithValue("@db", settings.Database.Trim());
                    var v = cmd.ExecuteScalar();
                    if (v != null && v is not DBNull) rcsi = Convert.ToBoolean(v, CultureInfo.InvariantCulture);
                }
                if (rcsi == null)
                    return new SqlServerTestResult(true,
                        $"Connected to {settings.Server.Trim()} (SQL Server {version}). The database {settings.Database.Trim()} does not exist yet: " +
                        "HemoIQ needs it created by the database administrator (see SQL Server setup in Help), then creates its tables at the first start.");

                using var db = new SqlConnection(settings.BuildSqlServerConnectionString());
                db.Open();
                int? schema = null;
                using (var cmd = db.CreateCommand())
                {
                    cmd.CommandText = "IF OBJECT_ID(N'schema_version', N'U') IS NOT NULL SELECT version FROM schema_version WHERE id = 1";
                    var v = cmd.ExecuteScalar();
                    if (v != null && v is not DBNull) schema = Convert.ToInt32(v, CultureInfo.InvariantCulture);
                }
                var schemaText = schema == null
                    ? "It has no HemoIQ tables yet; they are created at the first start."
                    : $"HemoIQ schema version {schema.Value.ToString(CultureInfo.InvariantCulture)}.";
                var rcsiText = rcsi == true
                    ? "Read committed snapshot is on."
                    : "WARNING: read committed snapshot is OFF; screens may wait while another workstation saves. Ask the DBA to turn it on.";
                return new SqlServerTestResult(true,
                    $"Connected to {settings.Server.Trim()} / {settings.Database.Trim()} (SQL Server {version}). {schemaText} {rcsiText}");
            }
            catch (Exception ex) when (ex is SqlException or InvalidOperationException or ArgumentException)
            {
                return new SqlServerTestResult(false, "Could not connect: " + ex.Message);
            }
        }
    }
}

using System;
using System.Text.Json;
using HemoIQ.Data;
using HemoIQ.Data.Providers;

namespace HemoIQ.Services
{
    /// <summary>
    /// The one-time "Copy SQLite Data to SQL Server" tool (#44). Checks that the source is the
    /// laboratory's SQLite database with an intact audit log, then copies it into the empty SQL
    /// Server database (<see cref="DatabaseService.ImportFromSqlite"/>, which verifies counts and the
    /// chain before committing) and records the copy in both audit logs.
    /// </summary>
    public static class DatabaseCopyService
    {
        public const string CopiedAction = "copied_to_sql_server";

        /// <summary>Why the copy cannot start, or null.</summary>
        public static string? Problem(DatabaseService source, DatabaseConnectionSettings target)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(target);
            if (source.IsSqlServer) return "This workstation already uses SQL Server; the copy starts from a SQLite database.";
            if (source.IsTrainingDatabase) return "Training mode: the training workspace is never copied.";
            if (!AccessControl.IsAdministrator(source)) return "Only an Administrator can copy the database.";
            if (!target.IsSqlServer) return "No SQL Server database is set. Set one in Tools > Database Connection first.";
            return target.Validate();
        }

        public static DatabaseCopyResult Copy(DatabaseService source, DatabaseConnectionSettings target, IProgress<string>? progress = null)
        {
            if (Problem(source, target) is string problem) throw new InvalidOperationException(problem);
            AccessControl.DemandAdministrator(source, "copy the database to SQL Server");
            var chain = AuditChain.Verify(source);
            if (!chain.Intact)
                throw new InvalidOperationException("The audit log of this database does not verify, so it is not copied: " + chain.Problem);

            DatabaseCopyResult result;
            using (var server = new DatabaseService(target, source.Session, source.Settings))
                result = server.ImportFromSqlite(source.DbPath, progress);

            source.AppendAudit(CopiedAction, "database", target.DisplayName, null, afterJson: JsonSerializer.Serialize(new
            {
                target = target.DisplayName,
                counts = result.Counts,
                auditEntries = result.AuditEntries,
            }));
            return result;
        }
    }
}

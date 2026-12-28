using System.Collections.Generic;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// Database maintenance: consistent backup copies (#18).
    /// Implemented by <see cref="DatabaseService"/>; depend on this narrower interface when a class
    /// needs only this area.
    /// </summary>
    public interface IDatabaseMaintenance
    {
        /// <summary>
        /// Writes a consistent copy of the database to <paramref name="path"/> and returns the live row
        /// counts of <see cref="DatabaseService.BackupVerifiedTables"/> taken at the same moment.
        /// </summary>
        Dictionary<string, long> BackupTo(string path);

        /// <summary>
        /// SQL Server (#30): a copy-only, checksummed full backup to a folder on the database server, then
        /// RESTORE VERIFYONLY. Returns the backup file path on the server.
        /// </summary>
        string BackUpSqlServer(string? serverFolder, System.DateTime nowLocal);
    }
}

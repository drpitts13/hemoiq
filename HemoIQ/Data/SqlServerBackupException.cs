using System;
using System.Linq;

namespace HemoIQ.Data
{
    /// <summary>A SQL Server backup (#30) could not be made or verified; the message says why in plain words.</summary>
    public sealed class SqlServerBackupException : InvalidOperationException
    {
        public SqlServerBackupException(string message, Exception? inner = null) : base(message, inner) { }

        /// <summary>The plain-words message for a failed BACKUP or RESTORE VERIFYONLY.</summary>
        public static string Explain(Microsoft.Data.SqlClient.SqlException ex, string path)
        {
            var numbers = ex.Errors.Cast<Microsoft.Data.SqlClient.SqlError>().Select(e => e.Number).ToHashSet();
            if (numbers.Contains(262) || numbers.Contains(229))
                return "Your SQL Server login is not allowed to back up this database (BACKUP DATABASE permission is missing). " +
                       "Ask the database administrator to add the login to the db_backupoperator role, or to back up the database for you. Nothing was changed.";
            if (numbers.Contains(3201) || numbers.Contains(3202) || numbers.Contains(5))
                return $"SQL Server could not write the backup to {path}. The path is on the database server, not this workstation: " +
                       "check that the folder exists there and that the SQL Server service account can write it (ServerBackupFolder in database.json).";
            if (numbers.Contains(3013) && numbers.Count == 1)
                return "SQL Server ended the backup abnormally: " + ex.Message;
            return (numbers.Any(n => n is 3241 or 3203 or 3242) ? "The backup was written but did not verify (RESTORE VERIFYONLY): " : "The SQL Server backup failed: ") + ex.Message;
        }
    }
}

using System.Collections.Generic;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// Changes other workstations made to a shared SQL Server database (#21), read from the audit
    /// sequence. Implemented by <see cref="DatabaseService"/> (DatabaseService.Changes.cs).
    /// </summary>
    public interface IChangeFeed
    {
        /// <summary>The audited changes other workstations made since the last poll; always empty on SQLite.</summary>
        IReadOnlyList<DatabaseChange> PollExternalChanges();
    }
}

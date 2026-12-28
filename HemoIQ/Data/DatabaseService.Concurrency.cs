using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HemoIQ.Data.Providers;
using HemoIQ.Models;

namespace HemoIQ.Data
{
    /// <summary>
    /// Optimistic concurrency for a database shared by several workstations (#44). Specimens and
    /// panel cells carry a <c>row_version</c> that a trigger increments on every update (migration 9).
    /// A screen keeps the version it read; confirming an identification and saving panel typing pass
    /// it back, and the write is refused with <see cref="ConcurrencyConflictException"/> when the row
    /// changed meanwhile, instead of silently overwriting the other workstation's change.
    /// </summary>
    public partial class DatabaseService
    {
        internal const string RowVersionMigrationDescription =
            "Row versions on specimens and panel cells, so a change made at another workstation is detected instead of overwritten";

        /// <summary>SQLite migration 9: row_version columns and the triggers that bump them.</summary>
        private void MigrateRowVersions()
        {
            if (!GetColumnNames("specimens").Contains("row_version"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN row_version INTEGER NOT NULL DEFAULT 0");
            if (!GetColumnNames("panel_cells").Contains("row_version"))
                ExecNonQuery("ALTER TABLE panel_cells ADD COLUMN row_version INTEGER NOT NULL DEFAULT 0");
            ExecNonQuery(@"
                CREATE TRIGGER IF NOT EXISTS trg_specimens_row_version AFTER UPDATE ON specimens
                FOR EACH ROW WHEN NEW.row_version = OLD.row_version
                BEGIN
                    UPDATE specimens SET row_version = OLD.row_version + 1 WHERE accession_number = NEW.accession_number;
                END");
            ExecNonQuery(@"
                CREATE TRIGGER IF NOT EXISTS trg_panel_cells_row_version AFTER UPDATE ON panel_cells
                FOR EACH ROW WHEN NEW.row_version = OLD.row_version
                BEGIN
                    UPDATE panel_cells SET row_version = OLD.row_version + 1 WHERE id = NEW.id;
                END");
        }

        internal const string EditRowVersionMigrationDescription =
            "Row versions on patients, panels, panel runs (their reactions), rules and users, so every edit detects a change made at another workstation";

        /// <summary>
        /// The tables migration 11 versions, with their key column. A panel run's version also moves
        /// when one of its reactions is added, changed or deleted, so a run's grades are one unit.
        /// </summary>
        internal static readonly (string Table, string Key)[] EditVersionedTables =
        {
            ("patients", "mrn"), ("panels", "panel_id"), ("panel_runs", "run_id"), ("rules", "rule_id"), ("users", "login"),
        };

        /// <summary>SQLite migration 11: row_version on the edited tables and the triggers that bump them.</summary>
        private void MigrateEditRowVersions()
        {
            foreach (var (table, key) in EditVersionedTables)
            {
                if (!GetColumnNames(table).Contains("row_version"))
                    ExecNonQuery($"ALTER TABLE {table} ADD COLUMN row_version INTEGER NOT NULL DEFAULT 0");
                ExecNonQuery($@"
                    CREATE TRIGGER IF NOT EXISTS trg_{table}_row_version AFTER UPDATE ON {table}
                    FOR EACH ROW WHEN NEW.row_version = OLD.row_version
                    BEGIN
                        UPDATE {table} SET row_version = OLD.row_version + 1 WHERE {key} = NEW.{key};
                    END");
            }
            foreach (var (when, row) in new[] { ("INSERT", "NEW"), ("UPDATE", "NEW"), ("DELETE", "OLD") })
                ExecNonQuery($@"
                    CREATE TRIGGER IF NOT EXISTS trg_reactions_{when.ToLowerInvariant()}_run_version AFTER {when} ON reactions
                    FOR EACH ROW
                    BEGIN
                        UPDATE panel_runs SET row_version = row_version + 1 WHERE run_id = {row}.run_id;
                    END");
        }

        /// <summary>SQL Server migration 11: the same columns and triggers as <see cref="MigrateEditRowVersions"/>.</summary>
        private void SqlServerEditRowVersions()
        {
            foreach (var (table, key) in EditVersionedTables)
            {
                ExecNonQuery($"ALTER TABLE {table} ADD row_version INT NOT NULL CONSTRAINT df_{table}_row_version DEFAULT 0");
                ExecNonQuery($@"
                    CREATE TRIGGER trg_{table}_row_version ON {table} AFTER UPDATE AS
                    BEGIN
                        SET NOCOUNT ON;
                        IF TRIGGER_NESTLEVEL(@@PROCID) > 1 OR UPDATE(row_version) RETURN;
                        UPDATE t SET row_version = t.row_version + 1
                        FROM {table} t JOIN inserted i ON i.{key} = t.{key};
                    END");
            }
            ExecNonQuery(@"
                CREATE TRIGGER trg_reactions_run_version ON reactions AFTER INSERT, UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    UPDATE pr SET row_version = pr.row_version + 1
                    FROM panel_runs pr
                    WHERE pr.run_id IN (SELECT run_id FROM inserted UNION SELECT run_id FROM deleted);
                END");
        }

        /// <summary>
        /// The current row version of one row of a versioned table, or null when the row does not
        /// exist. On SQL Server the read takes update locks, so inside a transaction nothing changes
        /// the row between this check and the write that follows it.
        /// </summary>
        private long? CurrentRowVersion(string table, string key, object id)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = Sql(
                $"SELECT row_version FROM {table} WHERE {key} = $id",
                $"SELECT row_version FROM {table} WITH (UPDLOCK, HOLDLOCK) WHERE {key} = $id");
            cmd.Parameters.AddWithValue("$id", id);
            var v = cmd.ExecuteScalar();
            return v == null || v is DBNull ? null : Convert.ToInt64(v, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Refuses an edit (<see cref="ConcurrencyConflictException"/>) when <paramref name="expected"/>
        /// is set and the row's version is no longer it: the record was changed (or deleted) at another
        /// workstation since the screen read it. Nothing is overwritten silently. A null
        /// <paramref name="expected"/> (a record not read from the database, or a caller that does not
        /// track versions) is not checked.
        /// </summary>
        /// <param name="what">The record in words, for the message: "Patient MRN-1", "Rule 'Anti-K'".</param>
        private void EnsureRowVersion(string table, string key, object id, long? expected, string what)
        {
            if (expected is not long version) return;
            var current = CurrentRowVersion(table, key, id);
            if (current == version) return;
            throw new ConcurrencyConflictException(
                $"{what} was {(current == null ? "deleted" : "changed")} at another workstation after you opened it. " +
                "Your changes were not saved. The record will be reloaded as it is now; review it and make your change again.");
        }

        /// <summary>Throws <see cref="ConcurrencyConflictException"/> when the specimen changed since its version was read (all of its fields).</summary>
        internal void EnsureSpecimenVersion(string accessionNumber, long? expected) =>
            EnsureRowVersion("specimens", "accession_number", accessionNumber, expected, $"Specimen {accessionNumber}");

        /// <summary>The current row version of each panel cell, by id (cells that no longer exist are missing).</summary>
        private Dictionary<int, long> PanelCellRowVersions(int panelId)
        {
            var map = new Dictionary<int, long>();
            using var cmd = CreateCommand();
            // On SQL Server the read takes update locks, so nothing changes the cells between this
            // check and the save in the same transaction.
            cmd.CommandText = Sql(
                "SELECT id, row_version FROM panel_cells WHERE panel_id = $id",
                "SELECT id, row_version FROM panel_cells WITH (UPDLOCK, HOLDLOCK) WHERE panel_id = $id");
            cmd.Parameters.AddWithValue("$id", panelId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) map[r.GetInt32(0)] = r.GetInt64(1);
            return map;
        }

        /// <summary>
        /// Throws <see cref="ConcurrencyConflictException"/> when a cell the user edited changed (or was
        /// removed) since it was read. Cells without a version (not read from the database) are not checked.
        /// </summary>
        private void EnsurePanelCellsUnchanged(int panelId, IEnumerable<PanelCell> edited)
        {
            var current = PanelCellRowVersions(panelId);
            var changed = edited
                .Where(c => c.RowVersion is long && (!current.TryGetValue(c.Id, out var v) || v != c.RowVersion))
                .Select(c => c.CellNumber)
                .ToList();
            if (changed.Count == 0) return;
            throw new ConcurrencyConflictException(
                $"The typing of panel #{panelId.ToString(CultureInfo.InvariantCulture)} cell(s) {string.Join(", ", changed)} " +
                "was changed at another workstation after you started editing. Your changes were not saved. " +
                "Cancel the edit, review the panel as it is now, and make your change again.");
        }

        /// <summary>Copies the stored row versions back onto the edited cells after a save, so a second save does not conflict with the first.</summary>
        private void RefreshPanelCellVersions(int panelId, IEnumerable<PanelCell> cells)
        {
            var current = PanelCellRowVersions(panelId);
            foreach (var c in cells)
                if (current.TryGetValue(c.Id, out var v)) c.RowVersion = v;
        }

        /// <summary>The message for a confirmation refused because the specimen changed meanwhile.</summary>
        private ConcurrencyConflictException SpecimenChangedConflict(string accessionNumber)
        {
            var now = GetSpecimen(accessionNumber);
            var detail = now == null
                ? "It was deleted."
                : now.HasFinalCall
                    ? $"It now has a confirmed identification ({now.FinalAntibodies}) by {now.IdentifiedBy} at {now.IdentifiedAt}."
                    : now.IsCancelled
                        ? $"The investigation was cancelled at {now.CancelledAt}."
                        : "Its reactions, analysis or details changed.";
            return new ConcurrencyConflictException(
                $"Specimen {accessionNumber} was changed at another workstation while you were reviewing it. {detail} " +
                "Your identification was not saved. Review the specimen as it is now (run the analysis again if needed) and confirm again.");
        }
    }
}

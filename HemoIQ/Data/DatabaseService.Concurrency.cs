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

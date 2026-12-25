using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using HemoIQ.Data.Providers;
using HemoIQ.Models;

namespace HemoIQ.Data
{
    /// <summary>The selected-cell inventory: single cells and vials kept outside full panels (table <c>selected_cells</c>).</summary>
    public partial class DatabaseService
    {
        public const int MaxSelectedCellVials = 999;

        /// <summary>Migration 7: the selected-cell inventory table.</summary>
        private void CreateSelectedCellsTable()
        {
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS selected_cells (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    cell_label TEXT NOT NULL CHECK (length(cell_label) BETWEEN 1 AND 60),
                    source TEXT,
                    lot_number TEXT,
                    expiration_date TEXT,
                    vial_count INTEGER NOT NULL DEFAULT 1 CHECK (vial_count BETWEEN 0 AND 999),
                    location TEXT,
                    status TEXT NOT NULL DEFAULT 'active' CHECK (status IN ('active','used_up','expired')),
                    antigens_json TEXT NOT NULL DEFAULT '{}',
                    special_types TEXT,
                    notes TEXT,
                    created_at TEXT NOT NULL
                )");
        }

        /// <summary>Every selected cell in the inventory, or only active ones, by label.</summary>
        public List<SelectedCellVial> GetSelectedCells(bool activeOnly = false)
        {
            var list = new List<SelectedCellVial>();
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM selected_cells" + (activeOnly ? " WHERE status = 'active'" : "") +
                              " ORDER BY cell_label COLLATE NOCASE, id";
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(ReadSelectedCell(r));
            return list;
        }

        public SelectedCellVial? GetSelectedCell(int id)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM selected_cells WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            return r.Read() ? ReadSelectedCell(r) : null;
        }

        /// <summary>Adds a selected cell to the inventory. Validated and audited (<c>add_selected_cell</c>). Returns its id.</summary>
        public int AddSelectedCell(SelectedCellVial vial)
        {
            EnsureCanRecord();
            ValidateSelectedCell(vial);
            return RunInTransaction(() =>
            {
                using var cmd = CreateCommand();
                cmd.CommandText = @"
                    INSERT INTO selected_cells (cell_label, source, lot_number, expiration_date, vial_count, location,
                        status, antigens_json, special_types, notes, created_at)
                    VALUES ($label, $source, $lot, $exp, $count, $loc, $status, $ag, $special, $notes, $created);
                    SELECT last_insert_rowid();";
                BindSelectedCell(cmd, vial);
                cmd.Parameters.AddWithValue("$created", DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
                var id = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                vial.Id = id;
                AppendAudit("add_selected_cell", "selected_cell", id.ToString(CultureInfo.InvariantCulture), null,
                    null, SelectedCellJson(vial));
                return id;
            });
        }

        /// <summary>
        /// Saves edits to a selected cell (label, source, lot, expiry, vials, location, status, profile, notes).
        /// Validated; audited with the before and after values (<c>update_selected_cell</c>). A save that changes nothing writes nothing.
        /// </summary>
        public void UpdateSelectedCell(SelectedCellVial vial, string? reason = null)
        {
            EnsureCanRecord();
            ValidateSelectedCell(vial);
            RunInTransaction(() =>
            {
                var before = GetSelectedCell(vial.Id)
                    ?? throw new ArgumentException($"Selected cell #{vial.Id} is not in the inventory.");
                var beforeJson = SelectedCellJson(before);
                var afterJson = SelectedCellJson(vial);
                if (beforeJson == afterJson) return;
                using var cmd = CreateCommand();
                cmd.CommandText = @"
                    UPDATE selected_cells SET cell_label = $label, source = $source, lot_number = $lot,
                        expiration_date = $exp, vial_count = $count, location = $loc, status = $status,
                        antigens_json = $ag, special_types = $special, notes = $notes
                    WHERE id = $id";
                BindSelectedCell(cmd, vial);
                cmd.Parameters.AddWithValue("$id", vial.Id);
                cmd.ExecuteNonQuery();
                AppendAudit("update_selected_cell", "selected_cell", vial.Id.ToString(CultureInfo.InvariantCulture),
                    reason, beforeJson, afterJson);
            });
        }

        /// <summary>
        /// Records vials taken for testing: lowers the count by <paramref name="vials"/> and marks the cell used up at
        /// zero. Refused for a cell that is not active, is expired, or has fewer vials. Audited
        /// (<c>use_selected_cell</c>) with the specimen it was used for. Returns the vials left.
        /// </summary>
        public int UseSelectedCellVials(int id, int vials, string? specimenId = null, string? reason = null)
        {
            EnsureCanRecord();
            if (vials < 1 || vials > MaxSelectedCellVials)
                throw new ArgumentException($"Vials used must be between 1 and {MaxSelectedCellVials}.");
            return RunInTransaction(() =>
            {
                var cell = GetSelectedCell(id) ?? throw new ArgumentException($"Selected cell #{id} is not in the inventory.");
                if (cell.Status != SelectedCellVial.Active)
                    throw new InvalidOperationException($"{cell.CellLabel} is {cell.StatusDisplay.ToLowerInvariant()}; only active cells can be used.");
                if (cell.IsExpired)
                    throw new InvalidOperationException($"{cell.CellLabel} expired {cell.ExpirationDate}; expired cells should not be used for testing.");
                if (vials > cell.VialCount)
                    throw new InvalidOperationException($"{cell.CellLabel} has {cell.VialCount} vial(s) left; {vials} cannot be used.");
                var left = cell.VialCount - vials;
                var status = left == 0 ? SelectedCellVial.UsedUp : SelectedCellVial.Active;
                using var cmd = CreateCommand();
                cmd.CommandText = "UPDATE selected_cells SET vial_count = $left, status = $status WHERE id = $id";
                cmd.Parameters.AddWithValue("$left", left);
                cmd.Parameters.AddWithValue("$status", status);
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
                AppendAudit("use_selected_cell", "selected_cell", id.ToString(CultureInfo.InvariantCulture), reason,
                    JsonSerializer.Serialize(new { vialCount = cell.VialCount, status = cell.Status }),
                    JsonSerializer.Serialize(new { vialCount = left, status, used = vials, specimen = specimenId }));
                return left;
            });
        }

        /// <summary>Sets a selected cell's status (active, used_up, expired). Audited (<c>set_selected_cell_status</c>); no change writes nothing.</summary>
        public void SetSelectedCellStatus(int id, string status, string? reason = null)
        {
            EnsureCanRecord();
            if (!SelectedCellVial.Statuses.Contains(status, StringComparer.Ordinal))
                throw new ArgumentException($"Status must be one of {string.Join(", ", SelectedCellVial.Statuses)}.");
            RunInTransaction(() =>
            {
                var cell = GetSelectedCell(id) ?? throw new ArgumentException($"Selected cell #{id} is not in the inventory.");
                if (cell.Status == status) return;
                using var cmd = CreateCommand();
                cmd.CommandText = "UPDATE selected_cells SET status = $status WHERE id = $id";
                cmd.Parameters.AddWithValue("$status", status);
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
                AppendAudit("set_selected_cell_status", "selected_cell", id.ToString(CultureInfo.InvariantCulture), reason,
                    JsonSerializer.Serialize(new { status = cell.Status }), JsonSerializer.Serialize(new { status }));
            });
        }

        private static void ValidateSelectedCell(SelectedCellVial v)
        {
            v.CellLabel = (v.CellLabel ?? "").Trim();
            if (v.CellLabel.Length is < 1 or > 60)
                throw new ArgumentException("The cell label is required (up to 60 characters).");
            if (v.VialCount < 0 || v.VialCount > MaxSelectedCellVials)
                throw new ArgumentException($"Vials must be between 0 and {MaxSelectedCellVials}.");
            if (!SelectedCellVial.Statuses.Contains(v.Status, StringComparer.Ordinal))
                throw new ArgumentException($"Status must be one of {string.Join(", ", SelectedCellVial.Statuses)}.");
            v.ExpirationDate = string.IsNullOrWhiteSpace(v.ExpirationDate) ? null : v.ExpirationDate.Trim();
            if (v.ExpirationDate != null &&
                !DateTime.TryParseExact(v.ExpirationDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new ArgumentException($"Expiration \"{v.ExpirationDate}\" must be a date as yyyy-MM-dd.");
            foreach (var (antigen, value) in v.Antigens)
            {
                if (!AntigenConstants.IsKnown(antigen))
                    throw new ArgumentException($"\"{antigen}\" is not a known antigen (names are case-sensitive).");
                if (!AntigenConstants.IsTypedAntigenValue(value) && value != AntigenConstants.AntigenNotTested)
                    throw new ArgumentException($"{antigen}: \"{value}\" is not an antigen typing (+, ++, - or NT).");
            }
            if (v.Antigens.Values.All(val => !AntigenConstants.IsTypedAntigenValue(val)))
                throw new ArgumentException("Enter the cell's antigen profile (for example Jk(a-b-) K- or Lub-).");
        }

        private static void BindSelectedCell(DbCommand cmd, SelectedCellVial v)
        {
            object Db(string? s) => string.IsNullOrWhiteSpace(s) ? DBNull.Value : s.Trim();
            cmd.Parameters.AddWithValue("$label", v.CellLabel);
            cmd.Parameters.AddWithValue("$source", Db(v.Source));
            cmd.Parameters.AddWithValue("$lot", Db(v.LotNumber));
            cmd.Parameters.AddWithValue("$exp", Db(v.ExpirationDate));
            cmd.Parameters.AddWithValue("$count", v.VialCount);
            cmd.Parameters.AddWithValue("$loc", Db(v.Location));
            cmd.Parameters.AddWithValue("$status", v.Status);
            cmd.Parameters.AddWithValue("$ag", SerializeAntigens(v.Antigens));
            cmd.Parameters.AddWithValue("$special", Db(v.SpecialTypes));
            cmd.Parameters.AddWithValue("$notes", Db(v.Notes));
        }

        private static string SerializeAntigens(Dictionary<string, string> antigens) =>
            JsonSerializer.Serialize(antigens
                .Where(kv => AntigenConstants.IsTypedAntigenValue(kv.Value))
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal));

        private static string SelectedCellJson(SelectedCellVial v) => JsonSerializer.Serialize(new
        {
            label = v.CellLabel,
            source = string.IsNullOrWhiteSpace(v.Source) ? null : v.Source.Trim(),
            lot = string.IsNullOrWhiteSpace(v.LotNumber) ? null : v.LotNumber.Trim(),
            expiration = v.ExpirationDate,
            vials = v.VialCount,
            location = string.IsNullOrWhiteSpace(v.Location) ? null : v.Location.Trim(),
            status = v.Status,
            profile = SerializeAntigens(v.Antigens),
            specialTypes = string.IsNullOrWhiteSpace(v.SpecialTypes) ? null : v.SpecialTypes.Trim(),
            notes = string.IsNullOrWhiteSpace(v.Notes) ? null : v.Notes.Trim(),
        });

        private static SelectedCellVial ReadSelectedCell(DbDataReader r)
        {
            var antigens = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(SafeGetString(r, "antigens_json") ?? "{}");
                if (parsed != null)
                    foreach (var (k, v) in parsed)
                        if (AntigenConstants.IsKnown(k)) antigens[k] = v;
            }
            catch (JsonException)
            {
                // A damaged profile reads as untyped rather than failing the whole list.
            }
            return new SelectedCellVial
            {
                Id = r.GetInt32(r.GetOrdinal("id")),
                CellLabel = r.GetString(r.GetOrdinal("cell_label")),
                Source = SafeGetString(r, "source"),
                LotNumber = SafeGetString(r, "lot_number"),
                ExpirationDate = SafeGetString(r, "expiration_date"),
                VialCount = SafeGetInt(r, "vial_count"),
                Location = SafeGetString(r, "location"),
                Status = SafeGetString(r, "status") ?? SelectedCellVial.Active,
                Antigens = antigens,
                SpecialTypes = SafeGetString(r, "special_types"),
                Notes = SafeGetString(r, "notes"),
                CreatedAt = SafeGetString(r, "created_at") ?? string.Empty,
            };
        }
    }
}

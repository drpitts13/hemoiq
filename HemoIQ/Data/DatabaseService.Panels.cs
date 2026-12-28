using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using HemoIQ.Data.Providers;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>Reagent panels, panel cells, antigen display order, extra antigens, and specimen-panel links.</summary>
    public partial class DatabaseService
    {
        // ── Panels ────────────────────────────────────────────────────────────

        public int AddPanel(string name, string? lotNumber, string? vendor,
            int numCells, string? expirationDate, bool includeAc, int startCell = 1, bool? isActive = null,
            string? catalogNumber = null, string? productLine = null, bool enzymeTreated = false,
            string? sourceUrl = null, string? sourceFormat = null, string? importedAt = null,
            string? specialNotes = null, string? sourceSha256 = null, string? sourceArtifactPath = null,
            bool startTypedNegative = false)
        {
            EnsureCanRecord();
            var today = DateTime.Now.ToString("yyyy-MM-dd");
            bool active = isActive ?? (expirationDate == null || string.Compare(expirationDate, today) >= 0);
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                INSERT INTO panels (name, lot_number, vendor, num_cells, expiration_date, include_ac, start_cell, is_active,
                    catalog_number, product_line, enzyme_treated, source_url, source_format, imported_at, special_notes,
                    source_sha256, source_artifact_path)
                VALUES ($name, $lot, $vendor, $num, $exp, $ac, $sc, $active,
                    $cat, $pline, $enz, $url, $fmt, $imp, $notes, $sha, $art);
                SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$name", name);
            cmd.Parameters.AddWithValue("$lot", (object?)lotNumber ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$vendor", (object?)vendor ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$num", numCells);
            cmd.Parameters.AddWithValue("$exp", (object?)expirationDate ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ac", includeAc ? 1 : 0);
            cmd.Parameters.AddWithValue("$sc", startCell);
            cmd.Parameters.AddWithValue("$active", active ? 1 : 0);
            cmd.Parameters.AddWithValue("$cat", (object?)catalogNumber ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$pline", (object?)productLine ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$enz", enzymeTreated ? 1 : 0);
            cmd.Parameters.AddWithValue("$url", (object?)sourceUrl ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$fmt", (object?)sourceFormat ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$imp", (object?)importedAt ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$notes", (object?)specialNotes ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$sha", (object?)sourceSha256 ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$art", (object?)sourceArtifactPath ?? DBNull.Value);
            var panelId = Convert.ToInt32(cmd.ExecuteScalar());

            // Cells start NT. Only synthetic demo data asks for negative, then types its positives.
            for (int i = startCell; i < startCell + numCells; i++)
                AddPanelCell(panelId, i.ToString(), startTypedNegative);
            if (includeAc)
                AddPanelCell(panelId, "AC", startTypedNegative);

            AppendAudit("add_panel", "panel", panelId.ToString(), null,
                afterJson: JsonSerializer.Serialize(new { name, lotNumber, vendor }));
            return panelId;
        }

        public Panel? GetPanel(int panelId)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM panels WHERE panel_id = $id";
            cmd.Parameters.AddWithValue("$id", panelId);
            using var r = cmd.ExecuteReader();
            return r.Read() ? ReadPanel(r) : null;
        }

        public List<Panel> GetAllPanels()
        {
            var list = new List<Panel>();
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM panels ORDER BY name";
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(ReadPanel(r));
            return list;
        }

        public List<Panel> GetActivePanels()
        {
            var list = new List<Panel>();
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM panels WHERE is_active = 1 ORDER BY name";
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(ReadPanel(r));
            return list;
        }

        public void UpdatePanel(int panelId, string name, string? lotNumber, string? vendor,
            int numCells, string? expirationDate, bool includeAc, int startCell = 1, bool isActive = true,
            string? catalogNumber = null, string? productLine = null, bool enzymeTreated = false,
            string? specialNotes = null, long? expectedRowVersion = null)
        {
            EnsureCanRecord();
            // Keep the cells that stay in range, with their typing; add only new cells and
            // remove only cells that fall out of range. Removing a cell with recorded
            // reactions is refused so test history keeps its antigram.
            var wanted = Enumerable.Range(startCell, numCells).Select(i => i.ToString()).ToList();
            if (includeAc) wanted.Add("AC");
            var existing = GetPanelCells(panelId);
            var removed = existing
                .Where(c => !wanted.Contains(c.CellNumber, StringComparer.OrdinalIgnoreCase))
                .Select(c => c.CellNumber)
                .ToList();
            var added = wanted
                .Where(w => !existing.Any(c => string.Equals(c.CellNumber, w, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            var tested = CellsWithReactions(panelId);
            var blocked = removed.Where(tested.Contains).ToList();
            if (blocked.Count > 0)
                throw new InvalidOperationException(
                    $"Cell(s) {string.Join(", ", blocked)} have recorded reactions and cannot be removed from this panel. " +
                    "Keep the cell range, or copy the panel to a new lot.");

            RunInTransaction(() =>
            {
                EnsureRowVersion("panels", "panel_id", panelId, expectedRowVersion, $"Panel #{panelId.ToString(CultureInfo.InvariantCulture)}");
                UpdatePanelCore(panelId, name, lotNumber, vendor, numCells, expirationDate,
                    includeAc, startCell, isActive, catalogNumber, productLine, enzymeTreated, specialNotes, removed, added);
            });
        }

        private HashSet<string> CellsWithReactions(int panelId)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT DISTINCT r.cell_number FROM reactions r JOIN panel_runs pr ON pr.run_id = r.run_id
                WHERE pr.panel_id = $id
                  AND (COALESCE(r.""IS"", 'NT') NOT IN ('NT', '') OR COALESCE(r.C37, 'NT') NOT IN ('NT', '')
                       OR COALESCE(r.AHG, 'NT') NOT IN ('NT', '') OR COALESCE(r.CC, 'NT') NOT IN ('NT', ''))";
            cmd.Parameters.AddWithValue("$id", panelId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) set.Add(r.GetString(0));
            return set;
        }

        private void UpdatePanelCore(int panelId, string name, string? lotNumber, string? vendor,
            int numCells, string? expirationDate, bool includeAc, int startCell, bool isActive,
            string? catalogNumber, string? productLine, bool enzymeTreated, string? specialNotes,
            List<string> removed, List<string> added)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                UPDATE panels SET name=$name, lot_number=$lot, vendor=$vendor,
                num_cells=$num, expiration_date=$exp, include_ac=$ac, start_cell=$sc, is_active=$active,
                catalog_number=$cat, product_line=$pline, enzyme_treated=$enz, special_notes=$notes
                WHERE panel_id=$id";
            cmd.Parameters.AddWithValue("$name", name);
            cmd.Parameters.AddWithValue("$lot", (object?)lotNumber ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$vendor", (object?)vendor ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$num", numCells);
            cmd.Parameters.AddWithValue("$exp", (object?)expirationDate ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ac", includeAc ? 1 : 0);
            cmd.Parameters.AddWithValue("$sc", startCell);
            cmd.Parameters.AddWithValue("$active", isActive ? 1 : 0);
            cmd.Parameters.AddWithValue("$cat", (object?)catalogNumber ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$pline", (object?)productLine ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$enz", enzymeTreated ? 1 : 0);
            cmd.Parameters.AddWithValue("$notes", (object?)specialNotes ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$id", panelId);
            cmd.ExecuteNonQuery();

            foreach (var cellNumber in removed)
            {
                using var del = CreateCommand();
                del.CommandText = "DELETE FROM panel_cells WHERE panel_id = $id AND cell_number = $cn";
                del.Parameters.AddWithValue("$id", panelId);
                del.Parameters.AddWithValue("$cn", cellNumber);
                del.ExecuteNonQuery();
            }
            foreach (var cellNumber in added)
                AddPanelCell(panelId, cellNumber);
            AppendAudit("update_panel", "panel", panelId.ToString(), null,
                afterJson: JsonSerializer.Serialize(new { name, lotNumber, vendor, cellsAdded = added, cellsRemoved = removed }));
        }

        public Panel? FindPanelByVendorLot(string? vendor, string? lotNumber)
        {
            if (string.IsNullOrWhiteSpace(lotNumber)) return null;
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT * FROM panels
                WHERE lot_number = $lot
                  AND ($vendor IS NULL OR vendor = $vendor)
                ORDER BY panel_id
                LIMIT 1";
            cmd.Parameters.AddWithValue("$lot", lotNumber.Trim());
            cmd.Parameters.AddWithValue("$vendor",
                string.IsNullOrWhiteSpace(vendor) ? DBNull.Value : vendor.Trim());
            using var r = cmd.ExecuteReader();
            return r.Read() ? ReadPanel(r) : null;
        }

        public void SetPanelVendorMetadata(int panelId, string? catalogNumber, string? productLine,
            bool enzymeTreated, string? sourceUrl, string? sourceFormat, string? importedAt,
            string? specialNotes, string? sourceSha256 = null, string? sourceArtifactPath = null)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                UPDATE panels SET catalog_number=$cat, product_line=$pline, enzyme_treated=$enz,
                    source_url=$url, source_format=$fmt, imported_at=$imp, special_notes=$notes,
                    source_sha256=$sha, source_artifact_path=$art
                WHERE panel_id=$id";
            cmd.Parameters.AddWithValue("$cat", (object?)catalogNumber ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$pline", (object?)productLine ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$enz", enzymeTreated ? 1 : 0);
            cmd.Parameters.AddWithValue("$url", (object?)sourceUrl ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$fmt", (object?)sourceFormat ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$imp", (object?)importedAt ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$notes", (object?)specialNotes ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$sha", (object?)sourceSha256 ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$art", (object?)sourceArtifactPath ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$id", panelId);
            cmd.ExecuteNonQuery();
        }

        public Panel? FindPriorVendorPanel(string? vendor, string? productLine, string? excludeLot)
        {
            if (string.IsNullOrWhiteSpace(vendor)) return null;
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT * FROM panels
                WHERE vendor = $vendor
                  AND ($pline IS NULL OR product_line IS NULL OR product_line = $pline)
                  AND ($lot IS NULL OR lot_number IS NULL OR lot_number != $lot)
                ORDER BY
                    CASE WHEN $pline IS NOT NULL AND product_line = $pline THEN 0 ELSE 1 END,
                    imported_at DESC,
                    panel_id DESC
                LIMIT 1";
            cmd.Parameters.AddWithValue("$vendor", vendor.Trim());
            cmd.Parameters.AddWithValue("$pline",
                string.IsNullOrWhiteSpace(productLine) ? DBNull.Value : productLine.Trim());
            cmd.Parameters.AddWithValue("$lot",
                string.IsNullOrWhiteSpace(excludeLot) ? DBNull.Value : excludeLot.Trim());
            using var r = cmd.ExecuteReader();
            return r.Read() ? ReadPanel(r) : null;
        }

        /// <summary>
        /// Activates or deactivates a panel. <paramref name="acknowledgedCoverage"/> records, on activation,
        /// the antigen-coverage gaps against the previous lot that the user reviewed and accepted.
        /// </summary>
        public void SetPanelActive(int panelId, bool active, Services.ActivationCoverage? acknowledgedCoverage = null)
        {
            EnsureCanRecord();
            using var cmd = CreateCommand();
            cmd.CommandText = "UPDATE panels SET is_active = $active WHERE panel_id = $id";
            cmd.Parameters.AddWithValue("$active", active ? 1 : 0);
            cmd.Parameters.AddWithValue("$id", panelId);
            cmd.ExecuteNonQuery();
            var gaps = active ? acknowledgedCoverage : null;
            AppendAudit(active ? "activate_panel" : "deactivate_panel", "panel", panelId.ToString(),
                gaps == null ? null : $"Activated with coverage gaps against {gaps.PriorLabel}",
                afterJson: gaps == null
                    ? JsonSerializer.Serialize(new { active })
                    : JsonSerializer.Serialize(new { active, priorPanelId = gaps.Prior.PanelId, coverageGaps = gaps.Gaps }));
        }

        /// <summary>How a panel has been used: linked specimens, recorded reaction rows, and
        /// linked specimens with a confirmed identification.</summary>
        public PanelUsage GetPanelUsage(int panelId)
        {
            var usage = new PanelUsage();
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT sp.specimen_id, COALESCE(s.final_antibodies, '')
                    FROM specimen_panels sp LEFT JOIN specimens s ON s.accession_number = sp.specimen_id
                    WHERE sp.panel_id = $id ORDER BY sp.specimen_id";
                cmd.Parameters.AddWithValue("$id", panelId);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    usage.LinkedSpecimens.Add(r.GetString(0));
                    if (!string.IsNullOrWhiteSpace(r.GetString(1))) usage.ConfirmedSpecimens.Add(r.GetString(0));
                }
            }
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT COUNT(*) FROM reactions r JOIN panel_runs pr ON pr.run_id = r.run_id
                    WHERE pr.panel_id = $id";
                cmd.Parameters.AddWithValue("$id", panelId);
                usage.ReactionCount = Convert.ToInt32(cmd.ExecuteScalar());
            }
            return usage;
        }

        /// <summary>
        /// Deletes a panel and, by cascade, its cells, runs and specimen links. Refused
        /// when the panel has recorded reactions or is linked to a confirmed
        /// identification, because that would erase test history; deactivate it
        /// instead. Linked specimens are recorded in the audit entry.
        /// </summary>
        public void DeletePanel(int panelId)
        {
            EnsureCanRecord();
            var usage = GetPanelUsage(panelId);
            if (usage.ProtectsHistory)
                throw new InvalidOperationException(
                    $"Panel #{panelId} cannot be deleted because it holds test history: {usage.Describe()}. " +
                    "Deactivate it instead so it is no longer offered for new testing.");
            RunInTransaction(() =>
            {
                using var cmd = CreateCommand();
                cmd.CommandText = "DELETE FROM panels WHERE panel_id = $id";
                cmd.Parameters.AddWithValue("$id", panelId);
                cmd.ExecuteNonQuery();
                AppendAudit("delete_panel", "panel", panelId.ToString(), null,
                    usage.LinkedSpecimens.Count == 0 ? null : JsonSerializer.Serialize(new { linkedSpecimens = usage.LinkedSpecimens }),
                    null);
            });
        }

        // ── Panel Cells ───────────────────────────────────────────────────────

        public void AddPanelCell(int panelId, string cellNumber, bool typedNegative = false)
        {
            var cols = string.Join(", ", AntigenMapper.AllColumns);
            // New cells start untested: a missing antigram must never read as antigen-negative.
            var initial = typedNegative ? "'-'" : $"'{AntigenConstants.AntigenNotTested}'";
            var vals = string.Join(", ", GetAllAntigenColumns(_ => initial));
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = $@"
                    INSERT INTO panel_cells (panel_id, cell_number, {cols})
                    VALUES ($pid, $cn, {vals})";
                cmd.Parameters.AddWithValue("$pid", panelId);
                cmd.Parameters.AddWithValue("$cn", cellNumber);
                cmd.ExecuteNonQuery();
            }

            long cellId;
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = "SELECT last_insert_rowid()";
                cellId = (long)(cmd.ExecuteScalar() ?? 0L);
            }
            SeedExtraAntigensForCell(panelId, (int)cellId);
        }

        public List<PanelCell> GetPanelCells(int panelId)
        {
            var list = new List<PanelCell>();
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT * FROM panel_cells WHERE panel_id = $id
                ORDER BY CASE WHEN cell_number = 'AC' THEN 999
                              ELSE CAST(cell_number AS INTEGER) END";
            cmd.Parameters.AddWithValue("$id", panelId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(ReadPanelCell(r));
            AttachExtraAntigens(list);
            return list;
        }

        public void UpdatePanelCellAntigen(int cellId, string antigen, string value)
        {
            EnsureCanRecord();
            EnsurePanelEditableWithoutAudit(PanelIdOfCell(cellId));
            UpdatePanelCellAntigenCore(cellId, antigen, value);
        }

        private void UpdatePanelCellAntigenCore(int cellId, string antigen, string value)
        {
            value = RequireAntigenValue(value, antigen, cellId);
            if (AntigenConstants.IsWarehouse(antigen))
            {
                UpsertExtraCellAntigen(cellId, antigen, value);
                return;
            }

            var col = AntigenMapper.GetColumn(antigen);
            using var cmd = CreateCommand();
            cmd.CommandText = $"UPDATE panel_cells SET {col} = $val WHERE id = $id";
            cmd.Parameters.AddWithValue("$val", value);
            cmd.Parameters.AddWithValue("$id", cellId);
            cmd.ExecuteNonQuery();
        }

        /// <summary>
        /// Panel typing is stored only as +, -, ++ (homozygous) or NT. Blank means NT. Anything else,
        /// for example "0", "w" or "+w", is refused rather than stored, because analysis would read it
        /// as untyped without saying so.
        /// </summary>
        private string RequireAntigenValue(string? value, string antigen, int cellId)
        {
            var v = (value ?? string.Empty).Trim();
            if (v.Length == 0) return AntigenConstants.AntigenNotTested;
            if (AntigenConstants.IsTypedAntigenValue(v) || v == AntigenConstants.AntigenNotTested) return v;
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT cell_number FROM panel_cells WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", cellId);
            var cell = cmd.ExecuteScalar() as string ?? $"#{cellId}";
            throw new ArgumentException(
                $"Cell {cell} {antigen}: \"{v}\" is not a panel typing value (+, -, ++ for homozygous, or NT).");
        }

        /// <summary>The value <see cref="UpdatePanelCell"/> would store for an antigen.</summary>
        private static string StoredTyping(PanelCell cell, string antigen) =>
            cell.Antigens.TryGetValue(antigen, out var v) &&
            (AntigenConstants.IsTypedAntigenValue(v) || v == AntigenConstants.AntigenNotTested)
                ? v
                : AntigenConstants.AntigenNotTested;

        /// <summary>
        /// Differences between the stored cells of a panel and edited copies, one line per
        /// change, e.g. "Cell 3 Jka: + → 0" or "Cell 3 donor: A1 → A2".
        /// </summary>
        public List<string> DescribePanelCellChanges(int panelId, IEnumerable<PanelCell> edited)
        {
            var stored = GetPanelCells(panelId).ToDictionary(c => c.Id);
            var extras = GetPanelExtraAntigens(panelId);
            var changes = new List<string>();
            foreach (var cell in edited)
            {
                if (!stored.TryGetValue(cell.Id, out var old)) continue;
                foreach (var ag in AntigenConstants.Antigens.Concat(extras))
                {
                    var before = StoredTyping(old, ag);
                    var after = StoredTyping(cell, ag);
                    if (AntigenConstants.IsWarehouse(ag) && !cell.Antigens.ContainsKey(ag)) continue;
                    if (before != after) changes.Add($"Cell {cell.CellNumber} {ag}: {before} → {after}");
                }
                void Meta(string label, string? before, string? after)
                {
                    var b = string.IsNullOrWhiteSpace(before) ? null : before.Trim();
                    var a = string.IsNullOrWhiteSpace(after) ? null : after.Trim();
                    if (b != a) changes.Add($"Cell {cell.CellNumber} {label}: {b ?? "—"} → {a ?? "—"}");
                }
                Meta("donor", old.DonorId, cell.DonorId);
                Meta("Rh phenotype", old.RhPhenotype, cell.RhPhenotype);
                Meta("special types", old.SpecialTypes, cell.SpecialTypes);
            }
            return changes;
        }

        /// <summary>
        /// Saves edited cell typing for a panel in one transaction and audits each change
        /// (<c>edit_panel_typing</c>). When the panel holds test history (recorded reactions
        /// or a confirmed identification), a reason is required, because the edit changes
        /// the evidence behind past results; the audit entry names the linked specimens.
        /// Returns the changes saved (empty when nothing changed).
        /// </summary>
        public List<string> SavePanelCellEdits(int panelId, IReadOnlyList<PanelCell> edited, string? reason = null)
        {
            EnsureCanRecord();
            var changes = DescribePanelCellChanges(panelId, edited);
            if (changes.Count == 0) return changes;
            var usage = GetPanelUsage(panelId);
            if (usage.ProtectsHistory && string.IsNullOrWhiteSpace(reason))
                throw new ReasonRequiredException(
                    $"Panel #{panelId} holds test history ({usage.Describe()}). A reason is required to change its typing: " +
                    string.Join("; ", changes.Take(5)) + (changes.Count > 5 ? "; …" : "") + ".", changes);

            var storedIds = GetPanelCells(panelId).Select(c => c.Id).ToHashSet();
            RunInTransaction(() =>
            {
                EnsurePanelCellsUnchanged(panelId, edited);
                foreach (var cell in edited.Where(c => storedIds.Contains(c.Id)))
                    UpdatePanelCellCore(cell);
                AppendAudit("edit_panel_typing", "panel", panelId.ToString(),
                    string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
                    usage.LinkedSpecimens.Count == 0 ? null : JsonSerializer.Serialize(new { linkedSpecimens = usage.LinkedSpecimens }),
                    JsonSerializer.Serialize(new { changes }));
            });
            RefreshPanelCellVersions(panelId, edited);
            return changes;
        }

        /// <summary>
        /// Writes one cell's typing directly, without an audit entry. Refused when the panel was used
        /// for a confirmed identification: such edits must go through <see cref="SavePanelCellEdits"/>,
        /// which requires a reason and audits the change.
        /// </summary>
        public void UpdatePanelCell(PanelCell cell)
        {
            EnsureCanRecord();
            EnsurePanelEditableWithoutAudit(PanelIdOfCell(cell.Id));
            UpdatePanelCellCore(cell);
        }

        private void UpdatePanelCellCore(PanelCell cell)
        {
            foreach (var ag in AntigenConstants.Antigens)
            {
                if (cell.Antigens.TryGetValue(ag, out var value) &&
                    (AntigenConstants.IsTypedAntigenValue(value) ||
                     value == AntigenConstants.AntigenNotTested))
                    UpdatePanelCellAntigenCore(cell.Id, ag, value);
                else
                    UpdatePanelCellAntigenCore(cell.Id, ag, AntigenConstants.AntigenNotTested);
            }
            foreach (var ag in AntigenConstants.WarehouseAntigens)
            {
                if (cell.Antigens.TryGetValue(ag, out var extra) &&
                    (AntigenConstants.IsTypedAntigenValue(extra) ||
                     extra == AntigenConstants.AntigenNotTested))
                    UpdatePanelCellAntigenCore(cell.Id, ag, extra);
            }
            UpdatePanelCellMetadataCore(cell.Id, cell.DonorId, cell.RhPhenotype, cell.SpecialTypes);
        }

        /// <summary>
        /// A panel behind a confirmed identification keeps its typing unless a reasoned, audited edit
        /// (<see cref="SavePanelCellEdits"/>) changes it. The direct, unaudited cell writers call this first.
        /// </summary>
        private void EnsurePanelEditableWithoutAudit(int? panelId)
        {
            if (panelId is not int id) return;
            var usage = GetPanelUsage(id);
            if (usage.ConfirmedSpecimens.Count > 0)
                throw new InvalidOperationException(
                    $"Panel #{id} was used for confirmed identification(s) ({usage.Describe()}). Change its typing with Edit " +
                    "on the Panels tab, which asks for a reason and records the change.");
        }

        private int? PanelIdOfCell(int cellId)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT panel_id FROM panel_cells WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", cellId);
            var v = cmd.ExecuteScalar();
            return v == null || v == DBNull.Value ? null : Convert.ToInt32(v);
        }

        public void UpdatePanelCellMetadata(int cellId, string? donorId, string? rhPhenotype, string? specialTypes)
        {
            EnsureCanRecord();
            EnsurePanelEditableWithoutAudit(PanelIdOfCell(cellId));
            UpdatePanelCellMetadataCore(cellId, donorId, rhPhenotype, specialTypes);
        }

        private void UpdatePanelCellMetadataCore(int cellId, string? donorId, string? rhPhenotype, string? specialTypes)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                UPDATE panel_cells
                SET donor_id = $donor, rh_phenotype = $rh, special_types = $notes
                WHERE id = $id";
            cmd.Parameters.AddWithValue("$donor", (object?)donorId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$rh", (object?)rhPhenotype ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$notes", (object?)specialTypes ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$id", cellId);
            cmd.ExecuteNonQuery();
        }

        public void DeletePanelCells(int panelId)
        {
            EnsureCanRecord();
            EnsurePanelEditableWithoutAudit(panelId);
            DeletePanelCellsCore(panelId);
        }

        private void DeletePanelCellsCore(int panelId)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = "DELETE FROM panel_cells WHERE panel_id = $id";
            cmd.Parameters.AddWithValue("$id", panelId);
            cmd.ExecuteNonQuery();
        }

        /// <summary>Replaces every cell on a panel in one transaction; a failure keeps the old cells.</summary>
        public void ReplacePanelCells(int panelId, IReadOnlyList<PanelCell> cells)
        {
            EnsureCanRecord();
            EnsurePanelEditableWithoutAudit(panelId);
            RunInTransaction(() => ReplacePanelCellsCore(panelId, cells));
        }

        private void ReplacePanelCellsCore(int panelId, IReadOnlyList<PanelCell> cells)
        {
            DeletePanelCellsCore(panelId);
            int numeric = 0;
            bool includeAc = false;
            int startCell = 1;
            bool startSet = false;
            foreach (var imported in cells)
            {
                AddPanelCell(panelId, imported.CellNumber);
                if (string.Equals(imported.CellNumber, "AC", StringComparison.OrdinalIgnoreCase))
                {
                    includeAc = true;
                    continue;
                }
                numeric++;
                if (int.TryParse(imported.CellNumber, out var n) && !startSet)
                {
                    startCell = n;
                    startSet = true;
                }
            }

            var created = GetPanelCells(panelId).ToDictionary(c => c.CellNumber, StringComparer.OrdinalIgnoreCase);
            var extrasOnImport = cells
                .SelectMany(c => c.Antigens.Keys)
                .Where(AntigenConstants.IsWarehouse)
                .Distinct()
                .ToList();
            foreach (var ag in extrasOnImport)
                AddPanelExtraAntigen(panelId, ag);

            foreach (var imported in cells)
            {
                if (!created.TryGetValue(imported.CellNumber, out var cell)) continue;
                foreach (var ag in AntigenConstants.Antigens)
                {
                    if (imported.Antigens.TryGetValue(ag, out var importedVal) &&
                        (AntigenConstants.IsTypedAntigenValue(importedVal) ||
                         importedVal == AntigenConstants.AntigenNotTested))
                        cell.SetAntigen(ag, importedVal);
                    else
                        cell.SetAntigen(ag, AntigenConstants.AntigenNotTested);
                }
                foreach (var ag in extrasOnImport)
                {
                    if (imported.HasTypedAntigen(ag))
                        cell.SetAntigen(ag, imported.GetTypedValue(ag)!);
                    else if (imported.Antigens.TryGetValue(ag, out var extraVal))
                        cell.SetAntigen(ag, extraVal);
                }
                cell.DonorId = imported.DonorId;
                cell.RhPhenotype = imported.RhPhenotype;
                cell.SpecialTypes = imported.SpecialTypes;
                UpdatePanelCellCore(cell);
            }

            using var cmd = CreateCommand();
            cmd.CommandText = @"
                UPDATE panels SET num_cells = $num, include_ac = $ac, start_cell = $sc
                WHERE panel_id = $id";
            cmd.Parameters.AddWithValue("$num", numeric);
            cmd.Parameters.AddWithValue("$ac", includeAc ? 1 : 0);
            cmd.Parameters.AddWithValue("$sc", startCell);
            cmd.Parameters.AddWithValue("$id", panelId);
            cmd.ExecuteNonQuery();
        }

        public void CopyPanelCells(int sourcePanelId, int targetPanelId)
        {
            EnsureCanRecord();
            EnsurePanelEditableWithoutAudit(targetPanelId);
            DeletePanelCellsCore(targetPanelId);
            var agCols = string.Join(", ", AntigenMapper.AllColumns);
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = $@"
                    INSERT INTO panel_cells (panel_id, cell_number, donor_id, rh_phenotype, special_types, {agCols})
                    SELECT {targetPanelId}, cell_number, donor_id, rh_phenotype, special_types, {agCols}
                    FROM panel_cells WHERE panel_id = $src";
                cmd.Parameters.AddWithValue("$src", sourcePanelId);
                cmd.ExecuteNonQuery();
            }

            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    DELETE FROM panel_extra_antigens WHERE panel_id = $tgt;
                    INSERT INTO panel_extra_antigens (panel_id, antigen_name)
                    SELECT $tgt, antigen_name FROM panel_extra_antigens WHERE panel_id = $src";
                cmd.Parameters.AddWithValue("$tgt", targetPanelId);
                cmd.Parameters.AddWithValue("$src", sourcePanelId);
                cmd.ExecuteNonQuery();
            }

            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    INSERT INTO panel_cell_extra_antigens (cell_id, antigen_name, value)
                    SELECT t.id, x.antigen_name, x.value
                    FROM panel_cell_extra_antigens x
                    JOIN panel_cells s ON s.id = x.cell_id AND s.panel_id = $src
                    JOIN panel_cells t ON t.panel_id = $tgt AND t.cell_number = s.cell_number";
                cmd.Parameters.AddWithValue("$src", sourcePanelId);
                cmd.Parameters.AddWithValue("$tgt", targetPanelId);
                cmd.ExecuteNonQuery();
            }

            CopyPanelAntigenOrder(sourcePanelId, targetPanelId);
        }

        // ── Panel antigen display order ───────────────────────────────────────

        public List<string> GetPanelAntigenOrder(int panelId)
        {
            var list = new List<string>();
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT antigen_name FROM panel_antigen_order
                WHERE panel_id = $id
                ORDER BY sort_index";
            cmd.Parameters.AddWithValue("$id", panelId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(0));
            return list;
        }

        public List<string> GetPanelDisplayAntigens(int panelId) =>
            AntigenConstants.ResolveDisplayOrder(
                GetPanelAntigenOrder(panelId),
                GetPanelExtraAntigens(panelId)).ToList();

        /// <summary>
        /// Antigens this panel actually types. A saved import order is the sheet
        /// set. Otherwise any antigen with a +/− on at least one cell is typed.
        /// Missing / NT values are not invented as negatives.
        /// </summary>
        public List<string> GetPanelTypedAntigens(int panelId)
        {
            var extras = GetPanelExtraAntigens(panelId);
            var order = GetPanelAntigenOrder(panelId);
            if (order.Count > 0)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var typed = new List<string>();
                foreach (var ag in order.Concat(extras))
                {
                    if (!AntigenConstants.IsKnown(ag) || !seen.Add(ag)) continue;
                    typed.Add(ag);
                }
                return typed;
            }

            var fromCells = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cell in GetPanelCells(panelId))
            {
                foreach (var ag in cell.Antigens.Keys)
                {
                    if (cell.HasTypedAntigen(ag))
                        fromCells.Add(ag);
                }
            }
            foreach (var extra in extras)
                fromCells.Add(extra);
            if (fromCells.Count == 0)
                return AntigenConstants.GetAnalyzedAntigens(extras).ToList();
            return AntigenConstants.GetAnalyzedAntigens(extras)
                .Where(fromCells.Contains)
                .ToList();
        }

        /// <summary>
        /// Saves a panel's antigen display order, audited (<c>set_antigen_order</c>) when a
        /// previously saved order changes. Order affects display only, not analysis.
        /// </summary>
        public void SetPanelAntigenOrder(int panelId, IReadOnlyList<string> antigens)
        {
            EnsureCanRecord();
            var previous = GetPanelAntigenOrder(panelId);
            SetPanelAntigenOrderCore(panelId, antigens);
            var current = GetPanelAntigenOrder(panelId);
            if (previous.Count > 0 && !previous.SequenceEqual(current))
                AppendAudit("set_antigen_order", "panel", panelId.ToString(), null,
                    JsonSerializer.Serialize(new { order = previous }), JsonSerializer.Serialize(new { order = current }));
        }

        private void SetPanelAntigenOrderCore(int panelId, IReadOnlyList<string> antigens)
        {
            using (var del = CreateCommand())
            {
                del.CommandText = "DELETE FROM panel_antigen_order WHERE panel_id = $id";
                del.Parameters.AddWithValue("$id", panelId);
                del.ExecuteNonQuery();
            }

            var extras = GetPanelExtraAntigens(panelId);
            var resolved = AntigenConstants.ResolveDisplayOrder(antigens, extras);
            using var insert = CreateCommand();
            insert.CommandText = @"
                INSERT INTO panel_antigen_order (panel_id, antigen_name, sort_index)
                VALUES ($pid, $ag, $idx)";
            insert.Parameters.AddWithValue("$pid", panelId);
            var agParam = insert.Parameters.AddWithValue("$ag", string.Empty);
            var idxParam = insert.Parameters.AddWithValue("$idx", 0);
            int i = 0;
            foreach (var ag in resolved)
            {
                if (!AntigenConstants.IsKnown(ag)) continue;
                agParam.Value = ag;
                idxParam.Value = i++;
                insert.ExecuteNonQuery();
            }
        }

        public void CopyPanelAntigenOrder(int sourcePanelId, int targetPanelId)
        {
            EnsureCanRecord();
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                DELETE FROM panel_antigen_order WHERE panel_id = $tgt;
                INSERT INTO panel_antigen_order (panel_id, antigen_name, sort_index)
                SELECT $tgt, antigen_name, sort_index
                FROM panel_antigen_order WHERE panel_id = $src";
            cmd.Parameters.AddWithValue("$tgt", targetPanelId);
            cmd.Parameters.AddWithValue("$src", sourcePanelId);
            cmd.ExecuteNonQuery();
        }

        // ── Warehouse / extra antigens ────────────────────────────────────────

        public List<string> GetPanelExtraAntigens(int panelId)
        {
            var assigned = new HashSet<string>(StringComparer.Ordinal);
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT antigen_name FROM panel_extra_antigens WHERE panel_id = $id";
            cmd.Parameters.AddWithValue("$id", panelId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) assigned.Add(r.GetString(0));
            return AntigenConstants.WarehouseAntigens.Where(assigned.Contains).ToList();
        }

        public List<string> GetExtraAntigensForPanels(IEnumerable<int> panelIds)
        {
            var ids = panelIds.Distinct().ToList();
            if (ids.Count == 0) return new();
            var assigned = new HashSet<string>(StringComparer.Ordinal);
            using var cmd = CreateCommand();
            cmd.CommandText = $@"
                SELECT DISTINCT antigen_name FROM panel_extra_antigens
                WHERE panel_id IN ({string.Join(",", ids)})";
            using var r = cmd.ExecuteReader();
            while (r.Read()) assigned.Add(r.GetString(0));
            return AntigenConstants.WarehouseAntigens.Where(assigned.Contains).ToList();
        }

        public bool PanelHasExtraAntigen(int panelId, string antigen)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT 1 FROM panel_extra_antigens
                WHERE panel_id = $id AND antigen_name = $ag LIMIT 1";
            cmd.Parameters.AddWithValue("$id", panelId);
            cmd.Parameters.AddWithValue("$ag", antigen);
            return cmd.ExecuteScalar() != null;
        }

        /// <summary>
        /// Adds an extra (warehouse) antigen column to a panel. Cells start as NT (not
        /// tested), so the antigen stays out of analysis until it is typed; it is never
        /// assumed negative. Audited when the column is new.
        /// </summary>
        public void AddPanelExtraAntigen(int panelId, string antigen)
        {
            EnsureCanRecord();
            if (!AntigenConstants.IsWarehouse(antigen)) return;
            int inserted;
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = Sql(@"
                    INSERT OR IGNORE INTO panel_extra_antigens (panel_id, antigen_name)
                    VALUES ($pid, $ag)", @"
                    INSERT INTO panel_extra_antigens (panel_id, antigen_name)
                    SELECT $pid, $ag
                    WHERE NOT EXISTS (SELECT 1 FROM panel_extra_antigens WITH (UPDLOCK, HOLDLOCK)
                                      WHERE panel_id = $pid AND antigen_name = $ag)");
                cmd.Parameters.AddWithValue("$pid", panelId);
                cmd.Parameters.AddWithValue("$ag", antigen);
                inserted = cmd.ExecuteNonQuery();
            }

            foreach (var cell in GetPanelCells(panelId))
            {
                if (cell.HasTypedAntigen(antigen)) continue;
                UpsertExtraCellAntigen(cell.Id, antigen, AntigenConstants.AntigenNotTested);
            }
            if (inserted > 0)
                AppendAudit("add_extra_antigen", "panel", panelId.ToString(), null, null,
                    JsonSerializer.Serialize(new { antigen }));

            var saved = GetPanelAntigenOrder(panelId);
            if (saved.Count > 0)
                SetPanelAntigenOrder(panelId, saved);
        }

        /// <summary>
        /// Removes an extra antigen column and its typing. Refused when the panel holds
        /// test history and any cell is typed for the antigen, because that typing is
        /// evidence behind past results. Audited with the removed values.
        /// </summary>
        public void RemovePanelExtraAntigen(int panelId, string antigen)
        {
            EnsureCanRecord();
            var typed = GetPanelCells(panelId)
                .Where(c => c.HasTypedAntigen(antigen))
                .ToDictionary(c => c.CellNumber, c => c.Antigens[antigen]);
            if (typed.Count > 0 && GetPanelUsage(panelId) is { ProtectsHistory: true } usage)
                throw new InvalidOperationException(
                    $"{antigen} is typed on {typed.Count} cell(s) of panel #{panelId}, which holds test history " +
                    $"({usage.Describe()}). Removing it would erase evidence behind those results. " +
                    "Mark individual values NT with Edit if they are wrong.");
            RunInTransaction(() => RemovePanelExtraAntigenCore(panelId, antigen, typed));
        }

        private void RemovePanelExtraAntigenCore(int panelId, string antigen, Dictionary<string, string> typed)
        {
            AppendAudit("remove_extra_antigen", "panel", panelId.ToString(), null,
                JsonSerializer.Serialize(new { antigen, typed }), null);
            var saved = GetPanelAntigenOrder(panelId);
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    DELETE FROM panel_cell_extra_antigens
                    WHERE antigen_name = $ag
                      AND cell_id IN (SELECT id FROM panel_cells WHERE panel_id = $pid)";
                cmd.Parameters.AddWithValue("$ag", antigen);
                cmd.Parameters.AddWithValue("$pid", panelId);
                cmd.ExecuteNonQuery();
            }
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    DELETE FROM panel_extra_antigens
                    WHERE panel_id = $pid AND antigen_name = $ag";
                cmd.Parameters.AddWithValue("$pid", panelId);
                cmd.Parameters.AddWithValue("$ag", antigen);
                cmd.ExecuteNonQuery();
            }
            if (saved.Count > 0)
                SetPanelAntigenOrder(panelId, saved);
        }

        private void SeedExtraAntigensForCell(int panelId, int cellId)
        {
            foreach (var ag in GetPanelExtraAntigens(panelId))
                UpsertExtraCellAntigen(cellId, ag, "-");
        }

        private void UpsertExtraCellAntigen(int cellId, string antigen, string value)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = Sql(@"
                INSERT INTO panel_cell_extra_antigens (cell_id, antigen_name, value)
                VALUES ($id, $ag, $val)
                ON CONFLICT(cell_id, antigen_name) DO UPDATE SET value = $val", @"
                UPDATE panel_cell_extra_antigens WITH (UPDLOCK, SERIALIZABLE) SET value = $val
                WHERE cell_id = $id AND antigen_name = $ag;
                IF @@ROWCOUNT = 0
                    INSERT INTO panel_cell_extra_antigens (cell_id, antigen_name, value) VALUES ($id, $ag, $val);");
            cmd.Parameters.AddWithValue("$id", cellId);
            cmd.Parameters.AddWithValue("$ag", antigen);
            cmd.Parameters.AddWithValue("$val", value);
            cmd.ExecuteNonQuery();
        }

        private void AttachExtraAntigens(IReadOnlyList<PanelCell> cells)
        {
            if (cells.Count == 0) return;
            var byId = cells.ToDictionary(c => c.Id);
            using var cmd = CreateCommand();
            cmd.CommandText = $@"
                SELECT cell_id, antigen_name, value
                FROM panel_cell_extra_antigens
                WHERE cell_id IN ({string.Join(",", byId.Keys)})";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var cellId = r.GetInt32(0);
                if (!byId.TryGetValue(cellId, out var cell)) continue;
                cell.Antigens[r.GetString(1)] = r.GetString(2);
            }
        }

        // ── Specimen-Panel Linking ─────────────────────────────────────────────

        public void LinkSpecimenPanel(string specimenId, int panelId)
        {
            EnsureCanRecord();
            EnsureSpecimenUnlocked(specimenId);
            try
            {
                using var cmd = CreateCommand();
                cmd.CommandText = @"
                    INSERT INTO specimen_panels (specimen_id, panel_id) VALUES ($sid, $pid)";
                cmd.Parameters.AddWithValue("$sid", specimenId);
                cmd.Parameters.AddWithValue("$pid", panelId);
                cmd.ExecuteNonQuery();
                AppendAudit("link_panel", "specimen", specimenId, null,
                    afterJson: JsonSerializer.Serialize(new { panelId, panel = PanelAuditName(panelId) }));
            }
            catch (DbException) { /* already linked */ }
        }

        public void UnlinkSpecimenPanel(string specimenId, int panelId)
        {
            EnsureCanRecord();
            EnsureSpecimenUnlocked(specimenId);
            // Analysis reads every run on the specimen, so detaching a panel that has grades would leave
            // evidence in the analysis that the specimen no longer lists.
            var graded = GetReactionRecords(specimenId)
                .Count(r => r.PanelId == panelId && r.Grades.Values.Any(Services.DataConsistencyCheck.IsGraded));
            if (graded > 0)
                throw new InvalidOperationException(
                    $"{PanelAuditName(panelId) ?? $"Panel #{panelId}"} has {graded} graded cell(s) for {specimenId}. " +
                    "Analysis uses them, so the panel stays attached. Clear its reactions on the Reactions tab (with a reason) first.");
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                DELETE FROM specimen_panels WHERE specimen_id = $sid AND panel_id = $pid";
            cmd.Parameters.AddWithValue("$sid", specimenId);
            cmd.Parameters.AddWithValue("$pid", panelId);
            if (cmd.ExecuteNonQuery() > 0)
                AppendAudit("unlink_panel", "specimen", specimenId, null,
                    beforeJson: JsonSerializer.Serialize(new { panelId, panel = PanelAuditName(panelId) }));
        }

        private string? PanelAuditName(int panelId)
        {
            var p = GetPanel(panelId);
            if (p == null) return null;
            return string.IsNullOrWhiteSpace(p.LotNumber) ? p.Name : $"{p.Name} (lot {p.LotNumber})";
        }

        /// <summary>
        /// Every panel each specimen was tested on (linked panels and panel runs), keyed by
        /// accession, in one query for Search. Each entry is (name, vendor, lot), ordered by name.
        /// </summary>
        public Dictionary<string, List<(string Name, string? Vendor, string? Lot)>> GetPanelsBySpecimen()
        {
            var map = new Dictionary<string, List<(string, string?, string?)>>(StringComparer.OrdinalIgnoreCase);
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT u.specimen_id, p.name, p.vendor, p.lot_number FROM (
                    SELECT specimen_id, panel_id FROM specimen_panels
                    UNION
                    SELECT specimen_id, panel_id FROM panel_runs
                ) u JOIN panels p ON p.panel_id = u.panel_id
                ORDER BY u.specimen_id, p.name, p.panel_id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var acc = r.GetString(0);
                if (!map.TryGetValue(acc, out var list)) map[acc] = list = new List<(string, string?, string?)>();
                list.Add((r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)));
            }
            return map;
        }

        public List<Panel> GetSpecimenPanels(string specimenId)
        {
            var list = new List<Panel>();
            using var cmd = CreateCommand();
            cmd.CommandText = @"
                SELECT p.* FROM panels p
                JOIN specimen_panels sp ON p.panel_id = sp.panel_id
                WHERE sp.specimen_id = $sid ORDER BY p.name";
            cmd.Parameters.AddWithValue("$sid", specimenId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(ReadPanel(r));
            return list;
        }

        /// <summary>
        /// Extra-antigen columns typed "-" on every cell (two or more) whose typing has no
        /// record of being entered or verified: no <c>add_extra_antigen</c> entry (columns
        /// added since that entry exists start as NT), no audited typing edit for the
        /// antigen, and no <c>verify_extra_antigen</c> entry. These are likely the old
        /// automatic negative default rather than real typing.
        /// </summary>
        public List<(Panel Panel, string Antigen, int Cells)> FindUnverifiedAllNegativeExtraAntigens()
        {
            var found = new List<(Panel, string, int)>();
            foreach (var panel in GetAllPanels())
            {
                var extras = GetPanelExtraAntigens(panel.PanelId);
                if (extras.Count == 0) continue;
                var cells = GetPanelCells(panel.PanelId)
                    .Where(c => !string.Equals(c.CellNumber, "AC", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (cells.Count < 2) continue;
                List<AuditEvent>? audit = null;
                foreach (var antigen in extras)
                {
                    if (!cells.All(c => c.Antigens.TryGetValue(antigen, out var v) && v == "-")) continue;
                    audit ??= GetAuditEventsForEntity("panel", panel.PanelId.ToString());
                    bool Mentions(AuditEvent e, string json) =>
                        json != null && json.Contains($"\"antigen\":\"{antigen}\"", StringComparison.Ordinal);
                    if (audit.Any(e => (e.Action is "add_extra_antigen" or "verify_extra_antigen") && Mentions(e, e.AfterJson ?? "")))
                        continue;
                    if (audit.Any(e => e.Action == "edit_panel_typing" && (e.AfterJson ?? "").Contains($" {antigen}: ", StringComparison.Ordinal)))
                        continue;
                    found.Add((panel, antigen, cells.Count));
                }
            }
            return found;
        }

        /// <summary>
        /// Records that a person checked an all-negative extra-antigen column against the
        /// antigram and it is correct. Needs the supervisor-review permission. Changes no
        /// typing; only the audit log and the Worklist.
        /// </summary>
        public void VerifyExtraAntigenTyping(int panelId, string antigen)
        {
            EnsureCanRecord();
            Services.AccessControl.Demand(this, Services.Permission.SupervisorReview);
            if (!GetPanelExtraAntigens(panelId).Contains(antigen))
                throw new ArgumentException($"{antigen} is not an extra antigen on panel #{panelId}.");
            AppendAudit("verify_extra_antigen", "panel", panelId.ToString(), null, null,
                JsonSerializer.Serialize(new { antigen, verified = "all cells negative" }));
        }
    }
}

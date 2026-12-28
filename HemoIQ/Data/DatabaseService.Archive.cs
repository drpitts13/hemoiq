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
    /// <summary>Database capacity, purge, archive, and restore.</summary>
    public partial class DatabaseService
    {
        // ── Capacity / purge ──────────────────────────────────────────────────

        public static string CutoffForKeepDays(int days) =>
            DateTime.Today.AddDays(-Math.Max(0, days)).ToString("yyyy-MM-dd");

        public long GetFileSizeBytes()
        {
            if (IsSqlServer) return SqlServerDataBytes();
            try
            {
                var info = new FileInfo(DbPath);
                info.Refresh();
                return info.Exists ? info.Length : 0;
            }
            catch
            {
                return 0;
            }
        }

        public DatabaseCapacityStatus GetCapacityStatus(long maxBytes)
        {
            if (maxBytes <= 0) maxBytes = 1;
            var fileBytes = GetFileSizeBytes();
            var percent = fileBytes * 100.0 / maxBytes;
            return new DatabaseCapacityStatus
            {
                FileBytes = fileBytes,
                MaxBytes = maxBytes,
                PercentUsed = percent,
                IsNearCapacity = percent >= DatabaseCapacityStatus.WarningPercent
            };
        }

        public void ApplyMaxPageCount(long maxBytes)
        {
            // On SQL Server the size limit is the database administrator's (file growth settings).
            if (maxBytes <= 0 || IsSqlServer) return;
            var pageSize = PragmaLong("page_size");
            if (pageSize <= 0) return;
            var pageCount = PragmaLong("page_count");
            var maxPages = maxBytes / pageSize;
            if (maxPages < pageCount) maxPages = pageCount;
            if (maxPages < 1) maxPages = 1;
            using var cmd = CreateCommand();
            cmd.CommandText = $"PRAGMA max_page_count = {maxPages};";
            cmd.ExecuteNonQuery();
        }

        public int CountSpecimensCreatedBefore(string cutoffDate)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM specimens WHERE created_date < $cutoff";
            cmd.Parameters.AddWithValue("$cutoff", cutoffDate);
            return Convert.ToInt32(cmd.ExecuteScalar());
        }

        public int CountConfirmedSpecimensCreatedBefore(string cutoffDate)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = @"SELECT COUNT(*) FROM specimens
                WHERE created_date < $cutoff AND final_antibodies IS NOT NULL AND trim(final_antibodies) <> ''";
            cmd.Parameters.AddWithValue("$cutoff", cutoffDate);
            return Convert.ToInt32(cmd.ExecuteScalar());
        }

        /// <param name="includeInventory">Also put the selected-cell inventory and competency records in the archive (#31); they stay live.</param>
        public PurgeResult PurgeSpecimensCreatedBefore(string cutoffDate, string? archivePath = null, bool includeInventory = true)
        {
            if (string.IsNullOrWhiteSpace(cutoffDate))
                throw new ArgumentException("Cutoff date is required.", nameof(cutoffDate));

            Services.AccessControl.Demand(this, Services.Permission.PurgeData);
            var count = CountSpecimensCreatedBefore(cutoffDate);
            if (count == 0)
            {
                return new PurgeResult
                {
                    SpecimensDeleted = 0,
                    ArchivePath = null,
                    FileSizeBytesAfter = GetFileSizeBytes()
                };
            }

            if (string.IsNullOrWhiteSpace(archivePath))
            {
                var confirmed = CountConfirmedSpecimensCreatedBefore(cutoffDate);
                if (confirmed > 0)
                    throw new InvalidOperationException(
                        $"{confirmed} of the {count} specimen(s) created before {cutoffDate} have a confirmed identification. " +
                        "Choose an archive file so that history is kept; nothing was purged.");
            }

            string? createdArchive = null;
            if (!string.IsNullOrWhiteSpace(archivePath))
            {
                createdArchive = Path.GetFullPath(archivePath);
                if (!IsSqlServer && string.Equals(createdArchive, Path.GetFullPath(DbPath), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Archive path cannot be the live database file.");
                // Archives are SQLite files on both providers (#44): local files by design.
                if (IsSqlServer)
                    CreateSpecimenArchiveFromSqlServer(cutoffDate, createdArchive, includeInventory);
                else
                    CreateSpecimenArchive(cutoffDate, createdArchive, includeInventory);
            }

            RunInTransaction(() =>
            {
                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = "DELETE FROM specimens WHERE created_date < $cutoff";
                    cmd.Parameters.AddWithValue("$cutoff", cutoffDate);
                    cmd.ExecuteNonQuery();
                }
                AppendAudit("purge", "database", cutoffDate, createdArchive,
                    afterJson: JsonSerializer.Serialize(new { count, archive = createdArchive, includeInventory = createdArchive != null && includeInventory }));
            });
            Vacuum();

            return new PurgeResult
            {
                SpecimensDeleted = count,
                ArchivePath = createdArchive,
                FileSizeBytesAfter = GetFileSizeBytes()
            };
        }

        public ArchiveInspection InspectArchive(string archivePath)
        {
            var path = ResolveArchivePath(archivePath);
            var liveAccessions = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in GetAllSpecimens())
                liveAccessions.Add(s.AccessionNumber);

            using var conn = OpenArchiveReadOnly(path);
            EnsureArchiveSpecimensTable(conn);

            var specimenCols = ArchiveColumnNames(conn, "specimens");
            var select = new List<string> { "accession_number", "type", "created_date" };
            foreach (var optional in new[] { "final_antibodies", "dat_result", "notes" })
            {
                if (specimenCols.Contains(optional))
                    select.Add(optional);
            }
            var specimens = new List<ArchiveSpecimenRow>();
            var antibodies = ArchiveAntibodiesBySpecimen(conn);
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = $@"
                    SELECT {string.Join(", ", select)}
                    FROM specimens
                    ORDER BY created_date, accession_number";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    var acc = reader.GetString(0);
                    string? finalId = null;
                    string? dat = null;
                    string? notes = null;
                    for (var i = 3; i < select.Count; i++)
                    {
                        var value = reader.IsDBNull(i) ? null : reader.GetString(i);
                        switch (select[i])
                        {
                            case "final_antibodies": finalId = value; break;
                            case "dat_result": dat = value; break;
                            case "notes": notes = value; break;
                        }
                    }
                    antibodies.TryGetValue(acc, out var listed);
                    specimens.Add(new ArchiveSpecimenRow
                    {
                        AccessionNumber = acc,
                        Type = reader.IsDBNull(1) ? "" : reader.GetString(1),
                        CreatedDate = reader.IsDBNull(2) ? "" : reader.GetString(2),
                        ExistsInLive = liveAccessions.Contains(acc),
                        Recorded = ArchiveSpecimenRow.FormatRecorded(finalId, dat, notes, listed)
                    });
                }
            }

            var panelCount = 0;
            if (TableExists(conn, "panels"))
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM panels";
                panelCount = Convert.ToInt32(cmd.ExecuteScalar());
            }

            string? earliest = null;
            string? latest = null;
            if (specimens.Count > 0)
            {
                earliest = specimens.Min(s => s.CreatedDate);
                latest = specimens.Max(s => s.CreatedDate);
            }

            var info = new FileInfo(path);
            return new ArchiveInspection
            {
                Path = path,
                FileBytes = info.Exists ? info.Length : 0,
                SpecimenCount = specimens.Count,
                PanelCount = panelCount,
                EarliestCreatedDate = earliest,
                LatestCreatedDate = latest,
                AlreadyInLiveCount = specimens.Count(s => s.ExistsInLive),
                Specimens = specimens
            };
        }

        /// <param name="includeInventory">Also restore the archive's selected cells and competency records (#31); a live row wins.</param>
        public RestoreResult RestoreArchive(string archivePath, bool includeInventory = true)
        {
            EnsureCanRecord();
            if (IsTrainingDatabase)
                throw new InvalidOperationException("Archives hold patient data and cannot be restored into the training workspace.");
            var path = ResolveArchivePath(archivePath);
            using (var probe = OpenArchiveReadOnly(path))
                EnsureArchiveSpecimensTable(probe);
            if (IsSqlServer)
                return RestoreArchiveIntoSqlServer(path, includeInventory);

            var skip = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in GetAllSpecimens())
                skip.Add(s.AccessionNumber);

            var panelsBefore = CountRows("panels");
            var archiveSpecimenCount = 0;
            var restored = 0;
            var inventory = new Dictionary<string, int>(StringComparer.Ordinal);

            try
            {
                AttachArchive(path);
                FillRestoreSkipTable(skip);

                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM archive.specimens";
                    archiveSpecimenCount = Convert.ToInt32(cmd.ExecuteScalar());
                }

                FillRestoreSkipPanels();
                CopyFromArchive("panels");
                CopyFromArchive("panel_cells");
                if (AttachedTableExists("panel_antigen_order"))
                    CopyFromArchive(
                        "panel_antigen_order",
                        "panel_id NOT IN (SELECT panel_id FROM restore_skip_panels)");
                if (AttachedTableExists("panel_extra_antigens"))
                    CopyFromArchive("panel_extra_antigens", "panel_id IN (SELECT panel_id FROM panels)");
                if (AttachedTableExists("panel_cell_extra_antigens"))
                    CopyFromArchive("panel_cell_extra_antigens", "cell_id IN (SELECT id FROM panel_cells)");

                restored = CopyFromArchive(
                    "specimens",
                    "accession_number NOT IN (SELECT accession_number FROM restore_skip)");
                CopyFromArchive(
                    "specimen_antibodies",
                    "specimen_id NOT IN (SELECT accession_number FROM restore_skip)");
                CopyFromArchive(
                    "specimen_ruleouts",
                    "specimen_id NOT IN (SELECT accession_number FROM restore_skip)");
                CopyFromArchive(
                    "specimen_panels",
                    "specimen_id NOT IN (SELECT accession_number FROM restore_skip)");
                CopyFromArchive(
                    "panel_runs",
                    "specimen_id NOT IN (SELECT accession_number FROM restore_skip)");
                CopyFromArchive(
                    "reactions",
                    "run_id IN (SELECT run_id FROM panel_runs)");
                if (AttachedTableExists("analysis_snapshots"))
                    CopyFromArchive(
                        "analysis_snapshots",
                        "specimen_id NOT IN (SELECT accession_number FROM restore_skip)");
                if (AttachedTableExists("specimen_titers"))
                    CopyFromArchive(
                        "specimen_titers",
                        "specimen_id NOT IN (SELECT accession_number FROM restore_skip)");
                if (AttachedTableExists("prenatal_records"))
                    CopyFromArchive(
                        "prenatal_records",
                        "specimen_id NOT IN (SELECT accession_number FROM restore_skip)");
                // Patient records travel with their specimens; a live record always wins (INSERT OR IGNORE).
                if (AttachedTableExists("patients"))
                    CopyFromArchive("patients");
                if (AttachedTableExists("patient_genotype"))
                    CopyFromArchive("patient_genotype");
                foreach (var table in new[] { "adsorption_aliquots", "critical_result_calls", "grid_reviews" })
                    if (AttachedTableExists(table))
                        CopyFromArchive(table, "specimen_id NOT IN (SELECT accession_number FROM restore_skip)");
                foreach (var table in new[] { "rhig_doses", "patient_medications", "special_product_requirements" })
                    if (AttachedTableExists(table))
                        CopyFromArchive(table);
                // The inventory snapshot (#31): rows no longer live come back; a live row wins.
                if (includeInventory)
                    foreach (var table in InventoryTables)
                        if (AttachedTableExists(table))
                            inventory[table] = CopyFromArchive(table);
            }
            finally
            {
                try { ExecNonQuery("DROP TABLE IF EXISTS restore_skip"); } catch { /* ignore */ }
                try { ExecNonQuery("DROP TABLE IF EXISTS restore_skip_panels"); } catch { /* ignore */ }
                try { DetachArchive(); } catch { /* ignore if not attached */ }
            }

            BumpSequence("panels", "panel_id");
            BumpSequence("panel_cells", "id");
            BumpSequence("specimen_antibodies", "id");
            BumpSequence("specimen_ruleouts", "id");
            BumpSequence("specimen_panels", "id");
            BumpSequence("panel_runs", "run_id");
            BumpSequence("reactions", "reaction_id");
            BumpSequence("analysis_snapshots", "id");
            BumpSequence("specimen_titers", "id");
            foreach (var table in new[] { "adsorption_aliquots", "critical_result_calls", "grid_reviews", "rhig_doses", "special_product_requirements" })
                BumpSequence(table, "id");
            foreach (var table in InventoryTables) BumpSequence(table, "id");

            AppendAudit("restore", "archive", path, null,
                afterJson: JsonSerializer.Serialize(new { restored, skipped = archiveSpecimenCount - restored, includeInventory, inventoryRestored = inventory }));

            return new RestoreResult
            {
                SpecimensRestored = restored,
                SpecimensSkipped = Math.Max(0, archiveSpecimenCount - restored),
                PanelsRestored = Math.Max(0, CountRows("panels") - panelsBefore),
                FileSizeBytesAfter = GetFileSizeBytes()
            };
        }

        private string ResolveArchivePath(string archivePath)
        {
            if (string.IsNullOrWhiteSpace(archivePath))
                throw new ArgumentException("Archive path is required.", nameof(archivePath));
            var path = Path.GetFullPath(archivePath);
            if (!File.Exists(path))
                throw new FileNotFoundException("Archive file not found.", path);
            if (!IsSqlServer && string.Equals(path, Path.GetFullPath(DbPath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("That file is the live database, not an archive.");
            return path;
        }

        private static SqliteConnection OpenArchiveReadOnly(string path)
        {
            var conn = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
            try
            {
                conn.Open();
                return conn;
            }
            catch
            {
                conn.Dispose();
                throw;
            }
        }

        private static void EnsureArchiveSpecimensTable(SqliteConnection conn)
        {
            if (!TableExists(conn, "specimens"))
                throw new InvalidOperationException("This file is not a valid HemoIQ archive.");
        }

        private static HashSet<string> ArchiveColumnNames(SqliteConnection conn, string table)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info({table})";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                names.Add(reader.GetString(1));
            return names;
        }

        private static Dictionary<string, List<string>> ArchiveAntibodiesBySpecimen(SqliteConnection conn)
        {
            var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            if (!TableExists(conn, "specimen_antibodies"))
                return map;
            var columns = ArchiveColumnNames(conn, "specimen_antibodies");
            if (!columns.Contains("antibody"))
                return map;
            var order = columns.Contains("probability")
                ? "specimen_id, probability DESC, antibody"
                : "specimen_id, antibody";
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $@"
                SELECT specimen_id, antibody
                FROM specimen_antibodies
                ORDER BY {order}";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (reader.IsDBNull(0) || reader.IsDBNull(1)) continue;
                var id = reader.GetString(0);
                if (!map.TryGetValue(id, out var list))
                {
                    list = new List<string>();
                    map[id] = list;
                }
                list.Add(reader.GetString(1));
            }
            return map;
        }

        private static bool TableExists(SqliteConnection conn, string table)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $n LIMIT 1";
            cmd.Parameters.AddWithValue("$n", table);
            return cmd.ExecuteScalar() != null;
        }

        private bool AttachedTableExists(string table)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT 1 FROM archive.sqlite_master WHERE type = 'table' AND name = $n LIMIT 1";
            cmd.Parameters.AddWithValue("$n", table);
            return cmd.ExecuteScalar() != null;
        }

        private int CountRows(string table)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM {table}";
            return Convert.ToInt32(cmd.ExecuteScalar());
        }

        private int CopyFromArchive(string table, string? extraWhere = null)
        {
            var liveCols = GetColumnNamesOrdered(table);
            var archiveCols = new HashSet<string>(GetAttachedColumnNamesOrdered(table), StringComparer.OrdinalIgnoreCase);
            var cols = liveCols.Where(archiveCols.Contains).ToList();
            if (cols.Count == 0) return 0;
            var quoted = string.Join(", ", cols.Select(QuoteIdent));
            var sql = $"INSERT OR IGNORE INTO {table} ({quoted}) SELECT {quoted} FROM archive.{table}";
            if (!string.IsNullOrEmpty(extraWhere))
                sql += " WHERE " + extraWhere;
            return ExecNonQueryCount(sql);
        }

        private List<string> GetColumnNamesOrdered(string table)
        {
            var list = new List<string>();
            using var cmd = CreateCommand();
            cmd.CommandText = $"PRAGMA table_info({table})";
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(1));
            return list;
        }

        private List<string> GetAttachedColumnNamesOrdered(string table)
        {
            var list = new List<string>();
            using var cmd = CreateCommand();
            cmd.CommandText = $"PRAGMA archive.table_info({table})";
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(1));
            return list;
        }

        private static string QuoteIdent(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

        private void FillRestoreSkipPanels()
        {
            ExecNonQuery("DROP TABLE IF EXISTS restore_skip_panels");
            ExecNonQuery("CREATE TEMP TABLE restore_skip_panels (panel_id INTEGER PRIMARY KEY)");
            ExecNonQuery("INSERT INTO restore_skip_panels (panel_id) SELECT panel_id FROM panels");
        }

        private void FillRestoreSkipTable(HashSet<string> skip)
        {
            ExecNonQuery("DROP TABLE IF EXISTS restore_skip");
            ExecNonQuery("CREATE TEMP TABLE restore_skip (accession_number TEXT PRIMARY KEY)");
            foreach (var acc in skip)
            {
                using var cmd = CreateCommand();
                cmd.CommandText = "INSERT INTO restore_skip (accession_number) VALUES ($a)";
                cmd.Parameters.AddWithValue("$a", acc);
                cmd.ExecuteNonQuery();
            }
        }

        private int ExecNonQueryCount(string sql)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = sql;
            return cmd.ExecuteNonQuery();
        }

        private void BumpSequence(string table, string idColumn)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = $@"
                INSERT INTO sqlite_sequence(name, seq)
                SELECT '{table}', COALESCE(MAX({idColumn}), 0) FROM {table}
                WHERE NOT EXISTS (SELECT 1 FROM sqlite_sequence WHERE name = '{table}');
                UPDATE sqlite_sequence
                SET seq = MAX(seq, (SELECT COALESCE(MAX({idColumn}), 0) FROM {table}))
                WHERE name = '{table}';";
            cmd.ExecuteNonQuery();
        }

        private void CreateSpecimenArchive(string cutoffDate, string archivePath, bool includeInventory)
        {
            var dir = Path.GetDirectoryName(archivePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            if (File.Exists(archivePath))
                File.Delete(archivePath);

            using (new DatabaseService(archivePath, Session, Settings))
            {
                // Creates the same schema, then releases the file for ATTACH.
            }

            try
            {
                AttachArchive(archivePath);
                CopyArchiveTable(@"
                    INSERT INTO archive.panels
                    SELECT * FROM panels
                    WHERE panel_id IN (
                        SELECT panel_id FROM specimen_panels
                        WHERE specimen_id IN (SELECT accession_number FROM specimens WHERE created_date < $cutoff)
                        UNION
                        SELECT panel_id FROM panel_runs
                        WHERE specimen_id IN (SELECT accession_number FROM specimens WHERE created_date < $cutoff)
                    )", cutoffDate);
                ExecNonQuery(@"
                    INSERT INTO archive.panel_cells
                    SELECT * FROM panel_cells
                    WHERE panel_id IN (SELECT panel_id FROM archive.panels)");
                ExecNonQuery(@"
                    INSERT INTO archive.panel_antigen_order
                    SELECT * FROM panel_antigen_order
                    WHERE panel_id IN (SELECT panel_id FROM archive.panels)");
                ExecNonQuery(@"
                    INSERT INTO archive.panel_extra_antigens
                    SELECT * FROM panel_extra_antigens
                    WHERE panel_id IN (SELECT panel_id FROM archive.panels)");
                ExecNonQuery(@"
                    INSERT INTO archive.panel_cell_extra_antigens
                    SELECT * FROM panel_cell_extra_antigens
                    WHERE cell_id IN (SELECT id FROM archive.panel_cells)");
                CopyArchiveTable(
                    "INSERT INTO archive.specimens SELECT * FROM specimens WHERE created_date < $cutoff",
                    cutoffDate);
                ExecNonQuery(@"
                    INSERT INTO archive.specimen_antibodies
                    SELECT * FROM specimen_antibodies
                    WHERE specimen_id IN (SELECT accession_number FROM archive.specimens)");
                ExecNonQuery(@"
                    INSERT INTO archive.specimen_ruleouts
                    SELECT * FROM specimen_ruleouts
                    WHERE specimen_id IN (SELECT accession_number FROM archive.specimens)");
                ExecNonQuery(@"
                    INSERT INTO archive.specimen_panels
                    SELECT * FROM specimen_panels
                    WHERE specimen_id IN (SELECT accession_number FROM archive.specimens)");
                ExecNonQuery(@"
                    INSERT INTO archive.panel_runs
                    SELECT * FROM panel_runs
                    WHERE specimen_id IN (SELECT accession_number FROM archive.specimens)");
                ExecNonQuery(@"
                    INSERT INTO archive.reactions
                    SELECT * FROM reactions
                    WHERE run_id IN (SELECT run_id FROM archive.panel_runs)");
                ExecNonQuery(@"
                    INSERT INTO archive.analysis_snapshots
                    SELECT * FROM analysis_snapshots
                    WHERE specimen_id IN (SELECT accession_number FROM archive.specimens)");
                ExecNonQuery(@"
                    INSERT INTO archive.specimen_titers
                    SELECT * FROM specimen_titers
                    WHERE specimen_id IN (SELECT accession_number FROM archive.specimens)");
                ExecNonQuery(@"
                    INSERT INTO archive.prenatal_records
                    SELECT * FROM prenatal_records
                    WHERE specimen_id IN (SELECT accession_number FROM archive.specimens)");
                // Per-patient clinical data of the archived specimens: copied (not removed, other
                // specimens of the patient still use it) so the archive is a complete record.
                CopyToAttachedArchive("patients",
                    "mrn IN (SELECT mrn FROM archive.specimens WHERE mrn IS NOT NULL)");
                CopyToAttachedArchive("patient_genotype",
                    "mrn IN (SELECT mrn FROM archive.specimens WHERE mrn IS NOT NULL)");
                // Clinical workflow records (round 2 #11-19).
                foreach (var table in new[] { "adsorption_aliquots", "critical_result_calls", "grid_reviews" })
                    CopyToAttachedArchive(table, "specimen_id IN (SELECT accession_number FROM archive.specimens)");
                foreach (var table in new[] { "rhig_doses", "patient_medications", "special_product_requirements" })
                    CopyToAttachedArchive(table, "mrn IN (SELECT mrn FROM archive.specimens WHERE mrn IS NOT NULL)");
                // Laboratory records (#31): a snapshot of the whole inventory and competency file; they stay live.
                if (includeInventory)
                    foreach (var table in InventoryTables)
                        CopyToAttachedArchive(table, "1 = 1");
            }
            finally
            {
                DetachArchive();
            }
        }

        private void CopyArchiveTable(string sql, string cutoffDate)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$cutoff", cutoffDate);
            cmd.ExecuteNonQuery();
        }

        private void AttachArchive(string path)
        {
            var escaped = path.Replace("'", "''");
            using var cmd = CreateCommand();
            cmd.CommandText = $"ATTACH DATABASE '{escaped}' AS archive";
            cmd.ExecuteNonQuery();
        }

        private void DetachArchive()
        {
            using var cmd = CreateCommand();
            cmd.CommandText = "DETACH DATABASE archive";
            cmd.ExecuteNonQuery();
        }

        private void Vacuum()
        {
            if (IsSqlServer) return; // SQL Server reuses freed pages; shrinking is the DBA's decision.
            using var cmd = CreateCommand();
            cmd.CommandText = "VACUUM";
            cmd.ExecuteNonQuery();
        }

        private long PragmaLong(string name)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = $"PRAGMA {name};";
            var value = cmd.ExecuteScalar();
            return value == null || value is DBNull ? 0 : Convert.ToInt64(value);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using HemoIQ.Data.Providers;
using HemoIQ.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Data.SqlClient;

namespace HemoIQ.Data
{
    /// <summary>
    /// Archives when the laboratory database is on SQL Server (#44). Archive files stay SQLite files
    /// (local files by design, opened with Tools &gt; Open Archive like any other), so purge copies
    /// the rows row by row from SQL Server into a new SQLite archive, and restore copies them back,
    /// with the same selection and the same "live record wins" rule as the SQLite path (ATTACH).
    /// </summary>
    public partial class DatabaseService
    {
        private const string OldSpecimens = "SELECT accession_number FROM specimens WHERE created_date < $cutoff";

        private const string ArchivedPanels =
            "SELECT panel_id FROM specimen_panels WHERE specimen_id IN (" + OldSpecimens + ") " +
            "UNION SELECT panel_id FROM panel_runs WHERE specimen_id IN (" + OldSpecimens + ")";

        /// <summary>
        /// What an archive holds, parent tables first: the table and the live-side WHERE clause that
        /// selects its rows for specimens created before <c>$cutoff</c>. Inventory (selected_cells),
        /// competency records, users, rules and the audit log are not patient-linked and stay live.
        /// </summary>
        public static readonly IReadOnlyList<(string Table, string Where)> ArchiveSelection = new[]
        {
            ("panels", "panel_id IN (" + ArchivedPanels + ")"),
            ("panel_cells", "panel_id IN (" + ArchivedPanels + ")"),
            ("panel_antigen_order", "panel_id IN (" + ArchivedPanels + ")"),
            ("panel_extra_antigens", "panel_id IN (" + ArchivedPanels + ")"),
            ("panel_cell_extra_antigens", "cell_id IN (SELECT id FROM panel_cells WHERE panel_id IN (" + ArchivedPanels + "))"),
            ("specimens", "created_date < $cutoff"),
            ("specimen_antibodies", "specimen_id IN (" + OldSpecimens + ")"),
            ("specimen_ruleouts", "specimen_id IN (" + OldSpecimens + ")"),
            ("specimen_panels", "specimen_id IN (" + OldSpecimens + ")"),
            ("panel_runs", "specimen_id IN (" + OldSpecimens + ")"),
            ("reactions", "run_id IN (SELECT run_id FROM panel_runs WHERE specimen_id IN (" + OldSpecimens + "))"),
            ("analysis_snapshots", "specimen_id IN (" + OldSpecimens + ")"),
            ("specimen_titers", "specimen_id IN (" + OldSpecimens + ")"),
            ("prenatal_records", "specimen_id IN (" + OldSpecimens + ")"),
            ("patients", "mrn IN (SELECT mrn FROM specimens WHERE created_date < $cutoff AND mrn IS NOT NULL)"),
            ("patient_genotype", "mrn IN (SELECT mrn FROM specimens WHERE created_date < $cutoff AND mrn IS NOT NULL)"),
            // Clinical workflow records (round 2 #11-19).
            ("adsorption_aliquots", "specimen_id IN (" + OldSpecimens + ")"),
            ("critical_result_calls", "specimen_id IN (" + OldSpecimens + ")"),
            ("grid_reviews", "specimen_id IN (" + OldSpecimens + ")"),
            ("rhig_doses", "mrn IN (SELECT mrn FROM specimens WHERE created_date < $cutoff AND mrn IS NOT NULL)"),
            ("patient_medications", "mrn IN (SELECT mrn FROM specimens WHERE created_date < $cutoff AND mrn IS NOT NULL)"),
            ("special_product_requirements", "mrn IN (SELECT mrn FROM specimens WHERE created_date < $cutoff AND mrn IS NOT NULL)"),
        };

        /// <summary>
        /// Laboratory records an archive also carries by default (#31): the whole selected-cell inventory and
        /// every competency record, as a snapshot taken at the purge. They are not patient data and they stay
        /// live (a purge never deletes them); restore brings back rows that are no longer live, and a live row
        /// always wins. The purge and restore dialogs can leave them out.
        /// </summary>
        public static readonly IReadOnlyList<string> InventoryTables = new[] { "selected_cells", "competency_records" };

        /// <summary>Tables an archive deliberately leaves out, with the reason (documented and tested).</summary>
        public static readonly IReadOnlyDictionary<string, string> TablesNotArchived = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["proficiency_surveys"] = "proficiency-testing survey records, not patient data",
            ["users"] = "staff accounts",
            ["role_permissions"] = "configuration",
            ["rules"] = "configuration",
            ["audit_events"] = "the audit log stays complete in the live database",
            ["audit_keys"] = "the audit log's key periods stay with the audit log",
            ["security_settings"] = "the laboratory's sign-in mode is configuration, not patient data",
            ["identification_rule_overrides"] = "a working setting for open analyses; each stored analysis snapshot (archived) records the rule used, who overrode it and why, and the audit log keeps every change",
            ["signatures"] = "electronic signature records are kept with the audit log for the retention period (21 CFR 11.10(c)); a purge does not remove them",
        };

        /// <summary>SQLite path: copies one table's selected rows into the attached archive by common column names.</summary>
        private void CopyToAttachedArchive(string table, string where)
        {
            if (!AttachedTableExists(table)) return;
            var archiveCols = new HashSet<string>(GetAttachedColumnNamesOrdered(table), StringComparer.OrdinalIgnoreCase);
            var cols = GetColumnNamesOrdered(table).Where(archiveCols.Contains).ToList();
            if (cols.Count == 0) return;
            var quoted = string.Join(", ", cols.Select(QuoteIdent));
            ExecNonQuery($"INSERT INTO archive.{table} ({quoted}) SELECT {quoted} FROM {table} WHERE {where}");
        }

        /// <summary>Data file size of the SQL Server database (for the capacity status).</summary>
        private long SqlServerDataBytes()
        {
            try
            {
                using var cmd = CreateCommand();
                cmd.CommandText = "SELECT SUM(CAST(size AS BIGINT)) * 8192 FROM sys.database_files WHERE type = 0";
                var v = cmd.ExecuteScalar();
                return v == null || v is DBNull ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture);
            }
            catch (DbException)
            {
                return 0;
            }
        }

        private static SqliteConnection OpenArchiveForWriting(string path)
        {
            var conn = new SqliteConnection($"Data Source={path};Pooling=False");
            conn.Open();
            return conn;
        }

        private static List<string> SqliteColumns(SqliteConnection conn, string table)
        {
            var list = new List<string>();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info({table})";
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(1));
            return list;
        }

        /// <summary>Purge on SQL Server: writes the archive (a new SQLite file) row by row in one transaction.</summary>
        private void CreateSpecimenArchiveFromSqlServer(string cutoffDate, string archivePath, bool includeInventory)
        {
            var dir = Path.GetDirectoryName(archivePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            if (File.Exists(archivePath))
                File.Delete(archivePath);
            using (new DatabaseService(archivePath, Session, Settings))
            {
                // Creates the archive with the current SQLite schema.
            }

            using var archive = OpenArchiveForWriting(archivePath);
            using var tx = archive.BeginTransaction();
            var selection = ArchiveSelection.Concat(includeInventory
                ? InventoryTables.Select(t => (Table: t, Where: "1 = 1"))
                : Enumerable.Empty<(string Table, string Where)>());
            foreach (var (table, where) in selection)
            {
                var archiveCols = new HashSet<string>(SqliteColumns(archive, table), StringComparer.OrdinalIgnoreCase);
                var cols = SqlServerColumnNames(table).Where(archiveCols.Contains).ToList();
                if (cols.Count == 0) continue;
                using var insert = archive.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = $"INSERT INTO {table} ({string.Join(", ", cols.Select(QuoteIdent))}) " +
                                     $"VALUES ({string.Join(", ", cols.Select((_, i) => "$p" + i.ToString(CultureInfo.InvariantCulture)))})";
                var parameters = cols.Select((_, i) => insert.Parameters.Add(new SqliteParameter("$p" + i.ToString(CultureInfo.InvariantCulture), null))).ToList();

                using var select = CreateCommand();
                select.CommandText = $"SELECT {string.Join(", ", cols.Select(QuoteIdent))} FROM {table} WHERE {where}";
                select.Parameters.AddWithValue("$cutoff", cutoffDate);
                using var r = select.ExecuteReader();
                while (r.Read())
                {
                    for (var i = 0; i < cols.Count; i++) parameters[i].Value = r.GetValue(i);
                    insert.ExecuteNonQuery();
                }
            }
            tx.Commit();
        }

        /// <summary>
        /// Restore on SQL Server: copies the archive's rows into the live database in one transaction,
        /// keeping every live record (a key that already exists is skipped, as INSERT OR IGNORE does) and
        /// skipping every specimen that is already live, with its child rows.
        /// </summary>
        private RestoreResult RestoreArchiveIntoSqlServer(string path, bool includeInventory)
        {
            var panelsBefore = CountRows("panels");
            var restored = 0;
            var archiveSpecimenCount = 0;
            using var archive = OpenArchiveReadOnly(path);
            using (var cmd = archive.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM specimens";
                archiveSpecimenCount = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }

            RunInTransaction(() =>
            {
                var liveSpecimens = new HashSet<string>(GetAllSpecimens().Select(s => s.AccessionNumber), StringComparer.Ordinal);
                var livePanelsBefore = LiveIds("SELECT panel_id FROM panels");
                bool NotLiveSpecimen(DbDataReader r) => !liveSpecimens.Contains(Convert.ToString(r["specimen_id"], CultureInfo.InvariantCulture) ?? "");

                CopyArchiveTable(archive, "panels");
                CopyArchiveTable(archive, "panel_cells");
                CopyArchiveTable(archive, "panel_antigen_order", r => !livePanelsBefore.Contains(Convert.ToInt64(r["panel_id"], CultureInfo.InvariantCulture)));
                var livePanels = LiveIds("SELECT panel_id FROM panels");
                CopyArchiveTable(archive, "panel_extra_antigens", r => livePanels.Contains(Convert.ToInt64(r["panel_id"], CultureInfo.InvariantCulture)));
                var liveCells = LiveIds("SELECT id FROM panel_cells");
                CopyArchiveTable(archive, "panel_cell_extra_antigens", r => liveCells.Contains(Convert.ToInt64(r["cell_id"], CultureInfo.InvariantCulture)));

                restored = CopyArchiveTable(archive, "specimens",
                    r => !liveSpecimens.Contains(Convert.ToString(r["accession_number"], CultureInfo.InvariantCulture) ?? ""));
                CopyArchiveTable(archive, "specimen_antibodies", NotLiveSpecimen);
                CopyArchiveTable(archive, "specimen_ruleouts", NotLiveSpecimen);
                CopyArchiveTable(archive, "specimen_panels", NotLiveSpecimen);
                CopyArchiveTable(archive, "panel_runs", NotLiveSpecimen);
                var liveRuns = LiveIds("SELECT run_id FROM panel_runs");
                CopyArchiveTable(archive, "reactions", r => liveRuns.Contains(Convert.ToInt64(r["run_id"], CultureInfo.InvariantCulture)));
                CopyArchiveTable(archive, "analysis_snapshots", NotLiveSpecimen);
                CopyArchiveTable(archive, "specimen_titers", NotLiveSpecimen);
                CopyArchiveTable(archive, "prenatal_records", NotLiveSpecimen);
                CopyArchiveTable(archive, "patients");
                CopyArchiveTable(archive, "patient_genotype");
                CopyArchiveTable(archive, "adsorption_aliquots", NotLiveSpecimen);
                CopyArchiveTable(archive, "critical_result_calls", NotLiveSpecimen);
                CopyArchiveTable(archive, "grid_reviews", NotLiveSpecimen);
                CopyArchiveTable(archive, "rhig_doses");
                CopyArchiveTable(archive, "patient_medications");
                CopyArchiveTable(archive, "special_product_requirements");
                var inventory = new Dictionary<string, int>(StringComparer.Ordinal);
                if (includeInventory)
                    foreach (var table in InventoryTables)
                        inventory[table] = CopyArchiveTable(archive, table);

                AppendAudit("restore", "archive", path, null,
                    afterJson: JsonSerializer.Serialize(new { restored, skipped = archiveSpecimenCount - restored, includeInventory, inventoryRestored = inventory }));
            });

            return new RestoreResult
            {
                SpecimensRestored = restored,
                SpecimensSkipped = Math.Max(0, archiveSpecimenCount - restored),
                PanelsRestored = Math.Max(0, CountRows("panels") - panelsBefore),
                FileSizeBytesAfter = GetFileSizeBytes()
            };
        }

        private HashSet<long> LiveIds(string sql)
        {
            var set = new HashSet<long>();
            using var cmd = CreateCommand();
            cmd.CommandText = sql;
            using var r = cmd.ExecuteReader();
            while (r.Read()) set.Add(r.GetInt64(0));
            return set;
        }

        /// <summary>
        /// Copies one archive table into the live SQL Server table by common column names, keeping
        /// archived ids (IDENTITY_INSERT), skipping rows <paramref name="include"/> rejects and rows whose
        /// key already exists. Returns the rows inserted.
        /// </summary>
        private int CopyArchiveTable(SqliteConnection archive, string table, Func<DbDataReader, bool>? include = null)
        {
            if (!TableExists(archive, table)) return 0;
            var liveCols = new HashSet<string>(SqlServerColumnNames(table), StringComparer.OrdinalIgnoreCase);
            var cols = SqliteColumns(archive, table).Where(liveCols.Contains).ToList();
            if (cols.Count == 0) return 0;
            var identity = SqlServerHasIdentity(table);
            if (identity) ExecNonQuery($"SET IDENTITY_INSERT {SqlServerSql.QuoteIdentifier(table)} ON");
            var inserted = 0;
            try
            {
                using var select = archive.CreateCommand();
                select.CommandText = $"SELECT {string.Join(", ", cols.Select(QuoteIdent))} FROM {table}";
                using var r = select.ExecuteReader();
                var insertSql = $"INSERT INTO {SqlServerSql.QuoteIdentifier(table)} ({string.Join(", ", cols.Select(SqlServerSql.QuoteIdentifier))}) " +
                                $"VALUES ({string.Join(", ", cols.Select((_, i) => "$p" + i.ToString(CultureInfo.InvariantCulture)))})";
                while (r.Read())
                {
                    if (include != null && !include(r)) continue;
                    using var insert = CreateCommand();
                    insert.CommandText = insertSql;
                    for (var i = 0; i < cols.Count; i++)
                        insert.Parameters.AddWithValue("$p" + i.ToString(CultureInfo.InvariantCulture), r.GetValue(i));
                    try
                    {
                        inserted += insert.ExecuteNonQuery();
                    }
                    catch (SqlException ex) when (ex.Number is 2627 or 2601)
                    {
                        // The key (or a unique combination) is already live: the live record wins.
                    }
                }
            }
            finally
            {
                if (identity) ExecNonQuery($"SET IDENTITY_INSERT {SqlServerSql.QuoteIdentifier(table)} OFF");
            }
            return inserted;
        }

        private bool SqlServerHasIdentity(string table)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT OBJECTPROPERTY(OBJECT_ID($t), 'TableHasIdentity')";
            cmd.Parameters.AddWithValue("$t", table);
            var v = cmd.ExecuteScalar();
            return v != null && v is not DBNull && Convert.ToInt64(v, CultureInfo.InvariantCulture) == 1;
        }
    }
}

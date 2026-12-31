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
    /// <summary>Schema creation and versioned migrations (PRAGMA user_version), and startup housekeeping.</summary>
    public partial class DatabaseService
    {
        /// <summary>
        /// The database's schema version: the last migration applied (SQLite <c>PRAGMA user_version</c>;
        /// on SQL Server the <c>schema_version</c> table).
        /// </summary>
        public int SchemaVersion => IsSqlServer ? SqlServerSchemaVersion() : (int)PragmaLong("user_version");

        /// <summary>
        /// One numbered schema change. <see cref="ApplyMigrations"/> runs each migration whose
        /// number is above the database's <c>PRAGMA user_version</c>, in order, each in its own
        /// transaction, and then sets user_version to its number. Add a new numbered migration
        /// for every schema change; never edit one that has been released (see
        /// docs/developer-conventions.md).
        /// </summary>
        public sealed class Migration
        {
            internal Migration(int number, string description, Action<DatabaseService> apply)
            {
                Number = number;
                Description = description;
                Apply = apply;
            }

            public int Number { get; }
            public string Description { get; }
            internal Action<DatabaseService> Apply { get; }
        }

        /// <summary>Every schema migration, in order. Numbers start at 1 and have no gaps.</summary>
        public static IReadOnlyList<Migration> Migrations => AllMigrations;

        /// <summary>The schema version this build of HemoIQ creates and expects: the highest migration number.</summary>
        public static int LatestSchemaVersion => AllMigrations[^1].Number;

        /// <summary>The migrations of this database's provider (SQLite or SQL Server; same numbers and descriptions).</summary>
        private IReadOnlyList<Migration> ProviderMigrations => IsSqlServer ? SqlServerMigrationList : AllMigrations;

        private static readonly Migration[] AllMigrations = BuildMigrations();

        private static Migration[] BuildMigrations() => new[]
        {
            // Databases from every version before numbered migrations have user_version 0.
            // Migration 1 keeps the earlier idempotent checks, so it brings any of them, or an
            // empty file, to the same schema. Add migration 2 and later below; never edit one
            // that has been released.
            new Migration(1, "Baseline schema: create missing tables, add missing columns, rebuild old reactions and users tables",
                db => db.MigrateToBaselineSchema()),
            new Migration(2, "Tamper-evident audit log: add prev_hash and row_hash to audit_events and chain the existing entries",
                db => db.MigrateAuditHashChain()),
            new Migration(3, "Medical Director role and configurable role permissions: rebuild users for the new role, add role_permissions with the default grants",
                db => db.MigrateRolePermissions()),
            new Migration(4, "Titer results per specimen and antibody (specimen_titers)",
                db => db.MigrateTiterResults()),
            new Migration(5, "Prenatal records for the HDFN assessment (prenatal_records)",
                db => db.MigratePrenatalRecords()),
            new Migration(6, "Competency results from training mode (competency_records)",
                db => db.MigrateCompetencyRecords()),
            new Migration(7, "Selected-cell inventory: selected_cells table for single cells and rare-cell vials",
                db => db.CreateSelectedCellsTable()),
            new Migration(8, "Add patient_genotype: structured molecular genotype per patient and gene, from imported genotyping reports",
                db => db.ExecNonQuery(@"
                    CREATE TABLE IF NOT EXISTS patient_genotype (
                        mrn TEXT NOT NULL CHECK (length(mrn) BETWEEN 1 AND 64),
                        gene TEXT NOT NULL CHECK (length(gene) BETWEEN 1 AND 8),
                        allele1 TEXT NOT NULL CHECK (length(allele1) BETWEEN 1 AND 40),
                        allele2 TEXT NOT NULL DEFAULT '' CHECK (length(allele2) <= 40),
                        predicted TEXT NOT NULL DEFAULT '',
                        reported_phenotype TEXT NOT NULL DEFAULT '',
                        sample_id TEXT NOT NULL DEFAULT '',
                        source_file TEXT NOT NULL DEFAULT '',
                        imported_at TEXT NOT NULL,
                        imported_by TEXT NOT NULL DEFAULT '',
                        PRIMARY KEY (mrn, gene)
                    )")),
            new Migration(9, RowVersionMigrationDescription,
                db => db.MigrateRowVersions()),
            new Migration(10, ClinicalWorkupMigrationDescription,
                db => db.MigrateClinicalWorkup()),
            new Migration(11, EditRowVersionMigrationDescription,
                db => db.MigrateEditRowVersions()),
            new Migration(12, AuditKeyMigrationDescription,
                db => db.MigrateAuditKeys()),
            new Migration(13, AccountsMigrationDescription,
                db => db.MigrateInAppAccounts()),
            new Migration(14, SignaturesMigrationDescription,
                db => db.MigrateSignatures()),
            new Migration(15, ReportingViewsMigrationDescription,
                db => db.MigrateReportingViews()),
            new Migration(16, ProficiencyMigrationDescription,
                db => db.MigrateProficiencySurveys()),
            new Migration(17, AdsorbingPhenotypeMigrationDescription,
                db => db.MigrateAdsorbingPhenotype()),
            new Migration(18, RuleOverrideMigrationDescription,
                db => db.MigrateIdentificationRuleOverrides()),
        };

        /// <summary>
        /// Applies every migration newer than the database's schema version. Each one runs in a
        /// transaction together with the user_version update, so a failed migration leaves the
        /// database at the previous version. Each applied migration is logged; on a database
        /// that already held tables it is also audited (<c>schema_migration</c>).
        /// </summary>
        private void ApplyMigrations()
        {
            if (IsSqlServer)
            {
                // Two workstations starting at once on a new database: one migrates, the other waits.
                WithSqlServerSchemaLock(ApplyMigrationsCore);
                return;
            }
            ApplyMigrationsCore();
        }

        private void ApplyMigrationsCore()
        {
            var version = SchemaVersion;
            var existing = version > 0 || HasAnyTable();
            if (version > LatestSchemaVersion)
                AppLog.Info($"Database schema version {version} is newer than this software's {LatestSchemaVersion}; no migrations applied.");
            foreach (var migration in ProviderMigrations.Where(m => m.Number > version))
            {
                var from = version;
                RunInTransaction(() =>
                {
                    migration.Apply(this);
                    SetSchemaVersion(migration.Number);
                    if (existing)
                        AppendAudit("schema_migration", "database", migration.Number.ToString(CultureInfo.InvariantCulture),
                            $"Migration {migration.Number}: {migration.Description}",
                            JsonSerializer.Serialize(new { schemaVersion = from }),
                            JsonSerializer.Serialize(new { schemaVersion = migration.Number }));
                });
                version = migration.Number;
                AppLog.Info($"Database schema migration {migration.Number} applied ({migration.Description}); schema version {from} -> {version}.");
            }
        }

        private bool HasAnyTable()
        {
            using var cmd = CreateCommand();
            cmd.CommandText = Sql(
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'",
                $"SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped = 0 AND name <> '{SqlServerSchemaVersionTable}'");
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
        }

        private void SetSchemaVersion(int number)
        {
            var n = number.ToString(CultureInfo.InvariantCulture);
            ExecNonQuery(Sql($"PRAGMA user_version = {n}",
                $"UPDATE {SqlServerSchemaVersionTable} SET version = {n} WHERE id = 1"));
        }

        /// <summary>
        /// Migration 1. The schema steps that ran on every start before numbered migrations;
        /// each is idempotent, so this upgrades a database from any earlier version (or
        /// creates a new one). Do not change it: add a new migration instead.
        /// </summary>
        private void MigrateToBaselineSchema()
        {
            CreateTables();
            MigrateSpecimenTimestamps();
            MigratePanelStartCell();
            MigrateActiveFlag();
            MigrateReactionsToRuns();
            MigrateSpecimenClinical();
            MigrateSpecimenFinalCall();
            MigrateWarehouseAntigens();
            MigratePanelAntigenOrder();
            MigrateVendorPanelMetadata();
            MigrateAuditAndSnapshots();
            MigrateReactionExtraPhases();
            MigrateAnalysisSnapshotRules();
            MigratePatients();
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS users (
                    login TEXT PRIMARY KEY COLLATE NOCASE CHECK (length(login) BETWEEN 1 AND 128),
                    initials TEXT NOT NULL CHECK (length(initials) BETWEEN 1 AND 12),
                    name TEXT,
                    role TEXT NOT NULL CHECK (role IN ('technologist','supervisor','administrator','readonly')),
                    active INTEGER NOT NULL DEFAULT 1
                )");
            MigrateUserRoles();
            ExecNonQuery("CREATE INDEX IF NOT EXISTS ix_audit_entity ON audit_events(entity_type, entity_id)");
        }

        // ── Schema ──────────────────────────────────────────────────────────

        private void CreateTables()
        {
            var antigenCols = string.Join(", ",
                GetAllAntigenColumns(col => $"{col} TEXT DEFAULT '-'"));

            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS specimens (
                    accession_number TEXT PRIMARY KEY,
                    type TEXT NOT NULL DEFAULT 'serum',
                    expiration_date TEXT,
                    created_date TEXT NOT NULL
                )");

            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS specimen_antibodies (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    specimen_id TEXT NOT NULL,
                    antibody TEXT NOT NULL,
                    probability REAL NOT NULL,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");

            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS specimen_ruleouts (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    specimen_id TEXT NOT NULL,
                    antibody TEXT NOT NULL,
                    ruleout_count INTEGER NOT NULL DEFAULT 0,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");

            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS panels (
                    panel_id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL,
                    lot_number TEXT,
                    vendor TEXT,
                    num_cells INTEGER NOT NULL,
                    expiration_date TEXT,
                    include_ac INTEGER DEFAULT 0
                )");

            ExecNonQuery($@"
                CREATE TABLE IF NOT EXISTS panel_cells (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    panel_id INTEGER NOT NULL,
                    cell_number TEXT NOT NULL,
                    {antigenCols},
                    FOREIGN KEY (panel_id) REFERENCES panels(panel_id) ON DELETE CASCADE
                )");

            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS specimen_panels (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    specimen_id TEXT NOT NULL,
                    panel_id INTEGER NOT NULL,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE,
                    FOREIGN KEY (panel_id) REFERENCES panels(panel_id) ON DELETE CASCADE,
                    UNIQUE(specimen_id, panel_id)
                )");

            // panel_runs: one row per (specimen, panel, cell-treatment, serum-treatment) combination.
            // This replaces the old implicit single-run assumption in the reactions table.
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS panel_runs (
                    run_id INTEGER PRIMARY KEY AUTOINCREMENT,
                    specimen_id TEXT NOT NULL,
                    panel_id INTEGER NOT NULL,
                    cell_treatment TEXT NOT NULL DEFAULT 'None',
                    serum_treatment TEXT NOT NULL DEFAULT 'None',
                    label TEXT,
                    created_date TEXT NOT NULL,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE,
                    FOREIGN KEY (panel_id) REFERENCES panels(panel_id) ON DELETE CASCADE,
                    UNIQUE(specimen_id, panel_id, cell_treatment, serum_treatment)
                )");

            // New reactions schema keyed on run_id instead of (specimen_id, panel_id).
            // MigrateReactionsToRuns handles upgrading existing databases.
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS reactions (
                    reaction_id INTEGER PRIMARY KEY AUTOINCREMENT,
                    run_id INTEGER NOT NULL,
                    cell_number TEXT NOT NULL,
                    ""IS"" TEXT DEFAULT 'NT',
                    C37 TEXT DEFAULT 'NT',
                    AHG TEXT DEFAULT 'NT',
                    CC TEXT DEFAULT 'NT',
                    FOREIGN KEY (run_id) REFERENCES panel_runs(run_id) ON DELETE CASCADE,
                    UNIQUE(run_id, cell_number)
                )");

            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS rules (
                    rule_id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL,
                    description TEXT,
                    antibody TEXT NOT NULL,
                    exception_antigen TEXT,
                    heterozygous_ok INTEGER DEFAULT 0,
                    min_ruleout_count INTEGER DEFAULT 3
                )");
        }

        private void MigrateSpecimenTimestamps()
        {
            var cols = GetColumnNames("specimens");
            if (!cols.Contains("reactions_updated_at"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN reactions_updated_at TEXT");
            if (!cols.Contains("last_analyzed_at"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN last_analyzed_at TEXT");
        }

        private void MigratePanelStartCell()
        {
            var cols = GetColumnNames("panels");
            if (!cols.Contains("start_cell"))
                ExecNonQuery("ALTER TABLE panels ADD COLUMN start_cell INTEGER NOT NULL DEFAULT 1");
        }

        private void MigrateActiveFlag()
        {
            var specCols = GetColumnNames("specimens");
            if (!specCols.Contains("is_active"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN is_active INTEGER NOT NULL DEFAULT 1");

            var panelCols = GetColumnNames("panels");
            if (!panelCols.Contains("is_active"))
                ExecNonQuery("ALTER TABLE panels ADD COLUMN is_active INTEGER NOT NULL DEFAULT 1");
        }

        private void MigrateSpecimenClinical()
        {
            var cols = GetColumnNames("specimens");
            if (!cols.Contains("notes"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN notes TEXT");
            if (!cols.Contains("phenotype"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN phenotype TEXT");
            if (!cols.Contains("previous_antibodies"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN previous_antibodies TEXT");
            if (!cols.Contains("dat_result"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN dat_result TEXT");
            if (!cols.Contains("genotype"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN genotype TEXT");
            if (!cols.Contains("transfusion_status"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN transfusion_status TEXT NOT NULL DEFAULT 'unknown' " +
                    "CHECK (transfusion_status IN ('unknown','none','transfused'))");
            if (!cols.Contains("last_transfusion_date"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN last_transfusion_date TEXT");
            if (!cols.Contains("transfusion_products"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN transfusion_products TEXT");
            if (!cols.Contains("transfusion_units"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN transfusion_units INTEGER");
            if (!cols.Contains("dat_igg"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN dat_igg TEXT");
            if (!cols.Contains("dat_c3"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN dat_c3 TEXT");
            if (!cols.Contains("hemolysis"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN hemolysis TEXT");
            if (!cols.Contains("mrn"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN mrn TEXT");
            if (!cols.Contains("pregnancy_status"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN pregnancy_status TEXT NOT NULL DEFAULT 'unknown' " +
                    "CHECK (pregnancy_status IN ('unknown','none','pregnant','recent'))");
            if (!cols.Contains("pregnancy_end_date"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN pregnancy_end_date TEXT");
            if (!cols.Contains("rhig_date"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN rhig_date TEXT");
            if (!cols.Contains("collected_at"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN collected_at TEXT");
            if (!cols.Contains("received_at"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN received_at TEXT");
            foreach (var col in new[] { "collector", "collection_location", "ordering_location", "ordering_provider" })
                if (!cols.Contains(col))
                    ExecNonQuery($"ALTER TABLE specimens ADD COLUMN {col} TEXT CHECK ({col} IS NULL OR length({col}) <= {OriginMaxLength})");
            if (!cols.Contains("source_accession"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN source_accession TEXT");
            if (!cols.Contains("encounter_number"))
                ExecNonQuery($"ALTER TABLE specimens ADD COLUMN encounter_number TEXT CHECK (encounter_number IS NULL OR length(encounter_number) <= {EncounterMaxLength})");
            ExecNonQuery("CREATE INDEX IF NOT EXISTS ix_specimens_source ON specimens(source_accession)");
            ExecNonQuery("CREATE INDEX IF NOT EXISTS ix_specimens_encounter ON specimens(encounter_number COLLATE NOCASE)");
            ExecNonQuery("CREATE INDEX IF NOT EXISTS ix_specimens_mrn ON specimens(mrn)");
        }

        private void MigratePatients()
        {
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS patients (
                    mrn TEXT PRIMARY KEY CHECK (length(mrn) BETWEEN 1 AND 64),
                    name TEXT,
                    date_of_birth TEXT,
                    blood_bank_comments TEXT,
                    transfusion_requirements TEXT,
                    updated_at TEXT
                )");
            var patientCols = GetColumnNames("patients");
            if (!patientCols.Contains("antigen_negative"))
                ExecNonQuery("ALTER TABLE patients ADD COLUMN antigen_negative TEXT");
            if (!patientCols.Contains("hpc_transplant"))
                ExecNonQuery("ALTER TABLE patients ADD COLUMN hpc_transplant TEXT NOT NULL DEFAULT 'none'");
            if (!patientCols.Contains("hpc_transplant_date"))
                ExecNonQuery("ALTER TABLE patients ADD COLUMN hpc_transplant_date TEXT");
            if (!patientCols.Contains("sex"))
                ExecNonQuery("ALTER TABLE patients ADD COLUMN sex TEXT NOT NULL DEFAULT 'unknown' " +
                             "CHECK (sex IN ('unknown','female','male','other'))");
            var ruleCols = GetColumnNames("rules");
            if (!ruleCols.Contains("separation_exempt"))
                ExecNonQuery("ALTER TABLE rules ADD COLUMN separation_exempt INTEGER NOT NULL DEFAULT 0");
            if (!ruleCols.Contains("separation_exempt_from"))
                ExecNonQuery("ALTER TABLE rules ADD COLUMN separation_exempt_from TEXT");
        }

        private void MigrateSpecimenFinalCall()
        {
            var cols = GetColumnNames("specimens");
            if (!cols.Contains("final_antibodies"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN final_antibodies TEXT");
            if (!cols.Contains("final_comment"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN final_comment TEXT");
            if (!cols.Contains("identified_by"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN identified_by TEXT");
            if (!cols.Contains("identified_at"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN identified_at TEXT");
            if (!cols.Contains("reviewed_by"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN reviewed_by TEXT");
            if (!cols.Contains("reviewed_at"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN reviewed_at TEXT");
            if (!cols.Contains("cancelled_at"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN cancelled_at TEXT");
            if (!cols.Contains("cancel_reason"))
                ExecNonQuery("ALTER TABLE specimens ADD COLUMN cancel_reason TEXT");
        }

        /// <summary>
        /// Warehouse antigens are stored per-panel rather than as wide columns so
        /// existing panels are not silently typed as antigen-negative.
        /// </summary>
        private void MigrateWarehouseAntigens()
        {
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS panel_extra_antigens (
                    panel_id INTEGER NOT NULL,
                    antigen_name TEXT NOT NULL,
                    PRIMARY KEY (panel_id, antigen_name),
                    FOREIGN KEY (panel_id) REFERENCES panels(panel_id) ON DELETE CASCADE
                )");

            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS panel_cell_extra_antigens (
                    cell_id INTEGER NOT NULL,
                    antigen_name TEXT NOT NULL,
                    value TEXT NOT NULL DEFAULT '-',
                    PRIMARY KEY (cell_id, antigen_name),
                    FOREIGN KEY (cell_id) REFERENCES panel_cells(id) ON DELETE CASCADE
                )");
        }

        private void MigratePanelAntigenOrder()
        {
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS panel_antigen_order (
                    panel_id INTEGER NOT NULL,
                    antigen_name TEXT NOT NULL,
                    sort_index INTEGER NOT NULL,
                    PRIMARY KEY (panel_id, antigen_name),
                    FOREIGN KEY (panel_id) REFERENCES panels(panel_id) ON DELETE CASCADE
                )");
        }

        /// <summary>Databases created before the Read-only role have a role CHECK without it; rebuild the table to allow it.</summary>
        private void MigrateUserRoles()
        {
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'users'";
            var sql = cmd.ExecuteScalar() as string;
            if (sql == null || sql.Contains("'readonly'")) return;
            RunInTransaction(() =>
            {
                ExecNonQuery(@"
                    CREATE TABLE users_v2 (
                        login TEXT PRIMARY KEY COLLATE NOCASE CHECK (length(login) BETWEEN 1 AND 128),
                        initials TEXT NOT NULL CHECK (length(initials) BETWEEN 1 AND 12),
                        name TEXT,
                        role TEXT NOT NULL CHECK (role IN ('technologist','supervisor','administrator','readonly')),
                        active INTEGER NOT NULL DEFAULT 1
                    )");
                ExecNonQuery("INSERT INTO users_v2 (login, initials, name, role, active) SELECT login, initials, name, role, active FROM users");
                ExecNonQuery("DROP TABLE users");
                ExecNonQuery("ALTER TABLE users_v2 RENAME TO users");
            });
        }

        private void MigrateVendorPanelMetadata()
        {
            var panelCols = GetColumnNames("panels");
            if (!panelCols.Contains("catalog_number"))
                ExecNonQuery("ALTER TABLE panels ADD COLUMN catalog_number TEXT");
            if (!panelCols.Contains("product_line"))
                ExecNonQuery("ALTER TABLE panels ADD COLUMN product_line TEXT");
            if (!panelCols.Contains("enzyme_treated"))
                ExecNonQuery("ALTER TABLE panels ADD COLUMN enzyme_treated INTEGER NOT NULL DEFAULT 0");
            if (!panelCols.Contains("source_url"))
                ExecNonQuery("ALTER TABLE panels ADD COLUMN source_url TEXT");
            if (!panelCols.Contains("source_format"))
                ExecNonQuery("ALTER TABLE panels ADD COLUMN source_format TEXT");
            if (!panelCols.Contains("imported_at"))
                ExecNonQuery("ALTER TABLE panels ADD COLUMN imported_at TEXT");
            if (!panelCols.Contains("special_notes"))
                ExecNonQuery("ALTER TABLE panels ADD COLUMN special_notes TEXT");
            if (!panelCols.Contains("source_sha256"))
                ExecNonQuery("ALTER TABLE panels ADD COLUMN source_sha256 TEXT");
            if (!panelCols.Contains("source_artifact_path"))
                ExecNonQuery("ALTER TABLE panels ADD COLUMN source_artifact_path TEXT");

            var cellCols = GetColumnNames("panel_cells");
            if (!cellCols.Contains("donor_id"))
                ExecNonQuery("ALTER TABLE panel_cells ADD COLUMN donor_id TEXT");
            if (!cellCols.Contains("rh_phenotype"))
                ExecNonQuery("ALTER TABLE panel_cells ADD COLUMN rh_phenotype TEXT");
            if (!cellCols.Contains("special_types"))
                ExecNonQuery("ALTER TABLE panel_cells ADD COLUMN special_types TEXT");
        }

        private void MigrateAuditAndSnapshots()
        {
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS audit_events (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    occurred_at_utc TEXT NOT NULL,
                    operator TEXT NOT NULL,
                    action TEXT NOT NULL,
                    entity_type TEXT,
                    entity_id TEXT,
                    reason TEXT,
                    before_json TEXT,
                    after_json TEXT
                )");

            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS analysis_snapshots (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    specimen_id TEXT NOT NULL,
                    analyzed_at_utc TEXT NOT NULL,
                    software_version TEXT NOT NULL,
                    settings_json TEXT NOT NULL,
                    input_fingerprint TEXT NOT NULL,
                    ruled_out_json TEXT,
                    suspected_json TEXT,
                    acs_json TEXT,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");
        }

        private void MigrateReactionExtraPhases()
        {
            var cols = GetColumnNames("reactions");
            if (!cols.Contains("extra_phases"))
                ExecNonQuery("ALTER TABLE reactions ADD COLUMN extra_phases TEXT");
        }

        private void MigrateAnalysisSnapshotRules()
        {
            var cols = GetColumnNames("analysis_snapshots");
            if (!cols.Contains("rule_engine_version"))
                ExecNonQuery("ALTER TABLE analysis_snapshots ADD COLUMN rule_engine_version TEXT");
            if (!cols.Contains("rules_json"))
                ExecNonQuery("ALTER TABLE analysis_snapshots ADD COLUMN rules_json TEXT");
            if (!cols.Contains("analyzed_by"))
                ExecNonQuery("ALTER TABLE analysis_snapshots ADD COLUMN analyzed_by TEXT");
            if (!cols.Contains("absorption_json"))
                ExecNonQuery("ALTER TABLE analysis_snapshots ADD COLUMN absorption_json TEXT");
            if (!cols.Contains("additional_testing_json"))
                ExecNonQuery("ALTER TABLE analysis_snapshots ADD COLUMN additional_testing_json TEXT");
        }

        private void DeactivateExpiredSpecimens() =>
            DeactivateExpired("specimens", "accession_number", "specimen");

        private void DeactivateExpiredPanels() =>
            DeactivateExpired("panels", "panel_id", "panel");

        /// <summary>
        /// Marks records whose expiration date has passed as inactive, at startup. Each one is
        /// audited (auto_deactivate_expired, with the expiration date) so the status change is
        /// never silent and appears on the record's history.
        /// </summary>
        private void DeactivateExpired(string table, string keyColumn, string entityType)
        {
            var today = DateTime.Now.ToString("yyyy-MM-dd");
            var expired = new List<(string Id, string Expiration)>();
            using (var select = CreateCommand())
            {
                select.CommandText = $@"
                    SELECT {keyColumn}, expiration_date FROM {table}
                    WHERE expiration_date IS NOT NULL AND expiration_date < $today AND is_active = 1";
                select.Parameters.AddWithValue("$today", today);
                using var r = select.ExecuteReader();
                while (r.Read()) expired.Add((Convert.ToString(r.GetValue(0))!, r.GetString(1)));
            }
            if (expired.Count == 0) return;
            RunInTransaction(() =>
            {
                foreach (var (id, expiration) in expired)
                {
                    using var cmd = CreateCommand();
                    cmd.CommandText = $"UPDATE {table} SET is_active = 0 WHERE {keyColumn} = $id AND is_active = 1";
                    cmd.Parameters.AddWithValue("$id", id);
                    cmd.ExecuteNonQuery();
                    AppendAudit("auto_deactivate_expired", entityType, id, $"Expired {expiration}; deactivated automatically at startup",
                        JsonSerializer.Serialize(new { isActive = true, expiration }),
                        JsonSerializer.Serialize(new { isActive = false, expiration }));
                }
            });
        }

        /// <summary>
        /// Upgrades existing databases that used the old reactions schema
        /// (specimen_id, panel_id, cell_number unique) to the new panel_runs-based schema.
        /// Safe to call on already-migrated databases (no-op when run_id column exists).
        /// </summary>
        private void MigrateReactionsToRuns()
        {
            var reactionCols = GetColumnNames("reactions");
            if (reactionCols.Contains("run_id")) return; // already migrated

            // The old reactions table has (specimen_id, panel_id, cell_number) columns.
            // We need to:
            //   1. Create panel_runs rows for every unique (specimen_id, panel_id) pair.
            //   2. Rebuild the reactions table with run_id as the FK.

            // One unit with the migration that calls it: a failure leaves the old table in place.
            RunInTransaction(() =>
            {
                // 1. Seed default (untreated) runs for every existing specimen-panel combo.
                ExecNonQuery(@"
                    INSERT OR IGNORE INTO panel_runs
                        (specimen_id, panel_id, cell_treatment, serum_treatment, label, created_date)
                    SELECT DISTINCT specimen_id, panel_id, 'None', 'None', 'Untreated', date('now')
                    FROM reactions");

                // 2. Create new reactions table.
                ExecNonQuery(@"
                    CREATE TABLE reactions_v2 (
                        reaction_id INTEGER PRIMARY KEY AUTOINCREMENT,
                        run_id INTEGER NOT NULL,
                        cell_number TEXT NOT NULL,
                        ""IS"" TEXT DEFAULT 'NT',
                        C37 TEXT DEFAULT 'NT',
                        AHG TEXT DEFAULT 'NT',
                        CC TEXT DEFAULT 'NT',
                        FOREIGN KEY (run_id) REFERENCES panel_runs(run_id) ON DELETE CASCADE,
                        UNIQUE(run_id, cell_number)
                    )");

                // 3. Copy rows; join on the untreated run we just created.
                ExecNonQuery(@"
                    INSERT INTO reactions_v2 (run_id, cell_number, ""IS"", C37, AHG, CC)
                    SELECT pr.run_id, r.cell_number, r.""IS"", r.C37, r.AHG, r.CC
                    FROM reactions r
                    JOIN panel_runs pr
                        ON pr.specimen_id = r.specimen_id
                       AND pr.panel_id    = r.panel_id
                       AND pr.cell_treatment  = 'None'
                       AND pr.serum_treatment = 'None'");

                // 4. Swap tables.
                ExecNonQuery("DROP TABLE reactions");
                ExecNonQuery("ALTER TABLE reactions_v2 RENAME TO reactions");
            });
        }

        private HashSet<string> GetColumnNames(string table)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (IsSqlServer)
            {
                foreach (var c in SqlServerColumnNames(table)) set.Add(c);
                return set;
            }
            using var cmd = CreateCommand();
            cmd.CommandText = $"PRAGMA table_info({table})";
            using var r = cmd.ExecuteReader();
            while (r.Read()) set.Add(r.GetString(1));
            return set;
        }
    }
}

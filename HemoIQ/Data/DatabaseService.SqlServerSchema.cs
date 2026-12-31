using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HemoIQ.Data.Providers;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>
    /// The SQL Server schema (#44): the same tables, columns, keys, unique constraints, checks,
    /// indexes and ON DELETE CASCADE foreign keys as the SQLite schema, created by the same
    /// numbered-migration mechanism. <see cref="SqlServerMigrations"/> is kept in lockstep with
    /// <see cref="Migrations"/>: the same numbers and descriptions (a test checks it), so a new SQLite
    /// migration needs its SQL Server counterpart here.
    /// <para>
    /// Type mapping: TEXT is NVARCHAR(MAX), or a bounded NVARCHAR where SQL Server needs one (keys,
    /// unique and indexed columns); INTEGER is INT (BIGINT for audit ids); REAL is FLOAT; AUTOINCREMENT
    /// is IDENTITY. Every text column uses the binary collation <see cref="SqlServerSql.BinaryCollation"/>
    /// so that comparison is case-sensitive like SQLite's (antigen K is not k), except logins, which are
    /// case-insensitive in both. Only two tables exist on SQL Server alone: <c>schema_version</c> (the
    /// equivalent of PRAGMA user_version) and <c>audit_chain_head</c> (the audit sequence, kept in the
    /// same transaction as each entry, because SQL Server does not roll identity values back).
    /// </para>
    /// </summary>
    public partial class DatabaseService
    {
        internal const string SqlServerSchemaVersionTable = "schema_version";
        internal const string SqlServerAuditHeadTable = "audit_chain_head";

        /// <summary>Tables that exist only in the SQL Server schema (bookkeeping, not laboratory data).</summary>
        public static IReadOnlyList<string> SqlServerOnlyTables { get; } = new[] { SqlServerSchemaVersionTable, SqlServerAuditHeadTable };

        private const string Bin = "COLLATE " + SqlServerSql.BinaryCollation;
        private const string TMax = "NVARCHAR(MAX) " + Bin;
        private static string T(int length) => $"NVARCHAR({length.ToString(CultureInfo.InvariantCulture)}) {Bin}";

        /// <summary>Accessions and other specimen keys.</summary>
        private static readonly string KeyText = T(200);

        /// <summary>The SQL Server migrations, in lockstep with <see cref="Migrations"/>.</summary>
        public static IReadOnlyList<Migration> SqlServerMigrations => SqlServerMigrationList;

        private static readonly Migration[] SqlServerMigrationList =
        {
            new Migration(1, "Baseline schema: create missing tables, add missing columns, rebuild old reactions and users tables",
                db => db.SqlServerBaselineSchema()),
            new Migration(2, "Tamper-evident audit log: add prev_hash and row_hash to audit_events and chain the existing entries",
                db => db.SqlServerAuditHashChain()),
            new Migration(3, "Medical Director role and configurable role permissions: rebuild users for the new role, add role_permissions with the default grants",
                db => db.SqlServerRolePermissions()),
            new Migration(4, "Titer results per specimen and antibody (specimen_titers)",
                db => db.SqlServerTiterResults()),
            new Migration(5, "Prenatal records for the HDFN assessment (prenatal_records)",
                db => db.ExecNonQuery($@"
                    CREATE TABLE prenatal_records (
                        specimen_id {KeyText} NOT NULL PRIMARY KEY,
                        gestational_weeks INT CHECK (gestational_weeks IS NULL OR gestational_weeks BETWEEN 0 AND 44),
                        gestational_days INT CHECK (gestational_days IS NULL OR gestational_days BETWEEN 0 AND 6),
                        estimated_delivery_date {TMax},
                        rhig_given {T(16)} NOT NULL DEFAULT 'unknown' CHECK (rhig_given IN ('unknown', 'no', 'yes')),
                        rhig_date {TMax},
                        partner_antigens {TMax},
                        notes {TMax},
                        updated_by {TMax},
                        updated_at {TMax},
                        FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                    )")),
            new Migration(6, "Competency results from training mode (competency_records)",
                db => db.ExecNonQuery($@"
                    CREATE TABLE competency_records (
                        id INT IDENTITY(1,1) PRIMARY KEY,
                        trainee_login {TMax} NOT NULL CHECK (LEN(trainee_login) BETWEEN 1 AND 128),
                        completed_at {TMax} NOT NULL,
                        cases {TMax} NOT NULL,
                        case_count INT NOT NULL CHECK (case_count >= 1),
                        correct_count INT NOT NULL CHECK (correct_count >= 0),
                        partial_count INT NOT NULL CHECK (partial_count >= 0),
                        missed_count INT NOT NULL CHECK (missed_count >= 0),
                        score_percent INT NOT NULL CHECK (score_percent BETWEEN 0 AND 100),
                        detail {TMax} NOT NULL,
                        recorded_by {TMax} NOT NULL
                    )")),
            new Migration(7, "Selected-cell inventory: selected_cells table for single cells and rare-cell vials",
                db => db.ExecNonQuery($@"
                    CREATE TABLE selected_cells (
                        id INT IDENTITY(1,1) PRIMARY KEY,
                        cell_label {TMax} NOT NULL CHECK (LEN(cell_label) BETWEEN 1 AND 60),
                        source {TMax},
                        lot_number {TMax},
                        expiration_date {TMax},
                        vial_count INT NOT NULL DEFAULT 1 CHECK (vial_count BETWEEN 0 AND 999),
                        location {TMax},
                        status {T(16)} NOT NULL DEFAULT 'active' CHECK (status IN ('active','used_up','expired')),
                        antigens_json {TMax} NOT NULL DEFAULT '{{}}',
                        special_types {TMax},
                        notes {TMax},
                        created_at {TMax} NOT NULL
                    )")),
            new Migration(8, "Add patient_genotype: structured molecular genotype per patient and gene, from imported genotyping reports",
                db => db.ExecNonQuery($@"
                    CREATE TABLE patient_genotype (
                        mrn {T(64)} NOT NULL CHECK (LEN(mrn) BETWEEN 1 AND 64),
                        gene {T(16)} NOT NULL CHECK (LEN(gene) BETWEEN 1 AND 8),
                        allele1 {TMax} NOT NULL CHECK (LEN(allele1) BETWEEN 1 AND 40),
                        allele2 {TMax} NOT NULL DEFAULT '' CHECK (LEN(allele2) <= 40),
                        predicted {TMax} NOT NULL DEFAULT '',
                        reported_phenotype {TMax} NOT NULL DEFAULT '',
                        sample_id {TMax} NOT NULL DEFAULT '',
                        source_file {TMax} NOT NULL DEFAULT '',
                        imported_at {TMax} NOT NULL,
                        imported_by {TMax} NOT NULL DEFAULT '',
                        PRIMARY KEY (mrn, gene)
                    )")),
            new Migration(9, RowVersionMigrationDescription,
                db => db.SqlServerRowVersions()),
            new Migration(10, ClinicalWorkupMigrationDescription,
                db => db.SqlServerClinicalWorkup()),
            new Migration(11, EditRowVersionMigrationDescription,
                db => db.SqlServerEditRowVersions()),
            new Migration(12, AuditKeyMigrationDescription,
                db => db.SqlServerAuditKeys()),
            new Migration(13, AccountsMigrationDescription,
                db => db.SqlServerInAppAccounts()),
            new Migration(14, SignaturesMigrationDescription,
                db => db.SqlServerSignatures()),
            new Migration(15, ReportingViewsMigrationDescription,
                db => db.SqlServerReportingViews()),
            new Migration(16, ProficiencyMigrationDescription,
                db => db.ExecNonQuery($@"
                    CREATE TABLE proficiency_surveys (
                        id INT IDENTITY(1,1) PRIMARY KEY,
                        program {T(40)} NOT NULL CHECK (LEN(program) BETWEEN 1 AND 40),
                        survey_id {T(40)} NOT NULL CHECK (LEN(survey_id) BETWEEN 1 AND 40),
                        specimen_id {T(40)} NOT NULL CHECK (LEN(specimen_id) BETWEEN 1 AND 40),
                        received_date {TMax},
                        technologist {TMax} NOT NULL CHECK (LEN(technologist) BETWEEN 1 AND 128),
                        panel_json {TMax} NOT NULL,
                        grades_json {TMax} NOT NULL,
                        lab_answer {TMax},
                        lab_comment {TMax},
                        answered_by {TMax},
                        answered_at {TMax},
                        graded_answer {TMax},
                        provider_grade {T(16)} CHECK (provider_grade IS NULL OR provider_grade IN ('acceptable', 'unacceptable', 'not_graded')),
                        graded_by {TMax},
                        graded_at {TMax},
                        created_by {TMax} NOT NULL,
                        created_at {TMax} NOT NULL,
                        UNIQUE (program, survey_id, specimen_id)
                    )")),
            new Migration(17, AdsorbingPhenotypeMigrationDescription,
                db => db.SqlServerAdsorbingPhenotype()),
            new Migration(18, RuleOverrideMigrationDescription,
                db => db.SqlServerIdentificationRuleOverrides()),
        };

        // ── Schema version and schema lock ──────────────────────────────────

        private int SqlServerSchemaVersion()
        {
            using var cmd = CreateCommand();
            cmd.CommandText = $@"
                IF OBJECT_ID(N'{SqlServerSchemaVersionTable}', N'U') IS NULL SELECT 0
                ELSE SELECT version FROM {SqlServerSchemaVersionTable} WHERE id = 1";
            var value = cmd.ExecuteScalar();
            return value == null || value is DBNull ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Runs <paramref name="body"/> holding a session application lock, so only one workstation
        /// creates or upgrades the schema at a time; the others wait and then find it current.
        /// </summary>
        private void WithSqlServerSchemaLock(Action body)
        {
            ExecNonQuery($@"
                DECLARE @lock INT;
                EXEC @lock = sp_getapplock @Resource = N'HemoIQ.schema', @LockMode = N'Exclusive',
                    @LockOwner = N'Session', @LockTimeout = 120000;
                IF @lock < 0 THROW 51001, N'Another workstation is upgrading the HemoIQ database schema; try again in a minute.', 1;
                IF OBJECT_ID(N'{SqlServerSchemaVersionTable}', N'U') IS NULL
                BEGIN
                    CREATE TABLE {SqlServerSchemaVersionTable} (id INT NOT NULL PRIMARY KEY CHECK (id = 1), version INT NOT NULL);
                    INSERT INTO {SqlServerSchemaVersionTable} (id, version) VALUES (1, 0);
                END");
            try
            {
                body();
            }
            finally
            {
                try
                {
                    ExecNonQuery("EXEC sp_releaseapplock @Resource = N'HemoIQ.schema', @LockOwner = N'Session'");
                }
                catch (System.Data.Common.DbException)
                {
                    // The lock ends with the session anyway.
                }
            }
        }

        private List<string> SqlServerColumnNames(string table)
        {
            var list = new List<string>();
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT name FROM sys.columns WHERE object_id = OBJECT_ID($t) ORDER BY column_id";
            cmd.Parameters.AddWithValue("$t", table);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(0));
            return list;
        }

        // ── Migrations ──────────────────────────────────────────────────────

        /// <summary>SQL Server migration 1: the schema SQLite migration 1 produces.</summary>
        private void SqlServerBaselineSchema()
        {
            ExecNonQuery($@"
                CREATE TABLE specimens (
                    accession_number {KeyText} NOT NULL PRIMARY KEY,
                    type {TMax} NOT NULL DEFAULT 'serum',
                    expiration_date {TMax},
                    created_date {TMax} NOT NULL,
                    reactions_updated_at {TMax},
                    last_analyzed_at {TMax},
                    is_active INT NOT NULL DEFAULT 1,
                    notes {TMax},
                    phenotype {TMax},
                    previous_antibodies {TMax},
                    dat_result {TMax},
                    genotype {TMax},
                    transfusion_status {T(16)} NOT NULL DEFAULT 'unknown' CHECK (transfusion_status IN ('unknown','none','transfused')),
                    last_transfusion_date {TMax},
                    transfusion_products {TMax},
                    transfusion_units INT,
                    dat_igg {TMax},
                    dat_c3 {TMax},
                    hemolysis {TMax},
                    mrn {T(200)},
                    pregnancy_status {T(16)} NOT NULL DEFAULT 'unknown' CHECK (pregnancy_status IN ('unknown','none','pregnant','recent')),
                    pregnancy_end_date {TMax},
                    rhig_date {TMax},
                    collected_at {TMax},
                    received_at {TMax},
                    collector {TMax} CHECK (collector IS NULL OR LEN(collector) <= {OriginMaxLength}),
                    collection_location {TMax} CHECK (collection_location IS NULL OR LEN(collection_location) <= {OriginMaxLength}),
                    ordering_location {TMax} CHECK (ordering_location IS NULL OR LEN(ordering_location) <= {OriginMaxLength}),
                    ordering_provider {TMax} CHECK (ordering_provider IS NULL OR LEN(ordering_provider) <= {OriginMaxLength}),
                    source_accession {KeyText},
                    encounter_number {T(EncounterMaxLength)} CHECK (encounter_number IS NULL OR LEN(encounter_number) <= {EncounterMaxLength}),
                    final_antibodies {TMax},
                    final_comment {TMax},
                    identified_by {TMax},
                    identified_at {TMax},
                    reviewed_by {TMax},
                    reviewed_at {TMax},
                    cancelled_at {TMax},
                    cancel_reason {TMax}
                )");
            ExecNonQuery("CREATE INDEX ix_specimens_source ON specimens(source_accession)");
            ExecNonQuery("CREATE INDEX ix_specimens_encounter ON specimens(encounter_number)");
            ExecNonQuery("CREATE INDEX ix_specimens_mrn ON specimens(mrn)");

            ExecNonQuery($@"
                CREATE TABLE specimen_antibodies (
                    id INT IDENTITY(1,1) PRIMARY KEY,
                    specimen_id {KeyText} NOT NULL,
                    antibody {TMax} NOT NULL,
                    probability FLOAT NOT NULL,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");
            ExecNonQuery($@"
                CREATE TABLE specimen_ruleouts (
                    id INT IDENTITY(1,1) PRIMARY KEY,
                    specimen_id {KeyText} NOT NULL,
                    antibody {TMax} NOT NULL,
                    ruleout_count INT NOT NULL DEFAULT 0,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");
            ExecNonQuery($@"
                CREATE TABLE panels (
                    panel_id INT IDENTITY(1,1) PRIMARY KEY,
                    name {TMax} NOT NULL,
                    lot_number {TMax},
                    vendor {TMax},
                    num_cells INT NOT NULL,
                    expiration_date {TMax},
                    include_ac INT DEFAULT 0,
                    start_cell INT NOT NULL DEFAULT 1,
                    is_active INT NOT NULL DEFAULT 1,
                    catalog_number {TMax},
                    product_line {TMax},
                    enzyme_treated INT NOT NULL DEFAULT 0,
                    source_url {TMax},
                    source_format {TMax},
                    imported_at {TMax},
                    special_notes {TMax},
                    source_sha256 {TMax},
                    source_artifact_path {TMax}
                )");
            var antigenCols = string.Join(",\n                    ",
                GetAllAntigenColumns(col => $"{col} {T(32)} DEFAULT '-'"));
            ExecNonQuery($@"
                CREATE TABLE panel_cells (
                    id INT IDENTITY(1,1) PRIMARY KEY,
                    panel_id INT NOT NULL,
                    cell_number {T(50)} NOT NULL,
                    {antigenCols},
                    donor_id {TMax},
                    rh_phenotype {TMax},
                    special_types {TMax},
                    FOREIGN KEY (panel_id) REFERENCES panels(panel_id) ON DELETE CASCADE
                )");
            ExecNonQuery($@"
                CREATE TABLE specimen_panels (
                    id INT IDENTITY(1,1) PRIMARY KEY,
                    specimen_id {KeyText} NOT NULL,
                    panel_id INT NOT NULL,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE,
                    FOREIGN KEY (panel_id) REFERENCES panels(panel_id) ON DELETE CASCADE,
                    UNIQUE (specimen_id, panel_id)
                )");
            ExecNonQuery($@"
                CREATE TABLE panel_runs (
                    run_id INT IDENTITY(1,1) PRIMARY KEY,
                    specimen_id {KeyText} NOT NULL,
                    panel_id INT NOT NULL,
                    cell_treatment {T(50)} NOT NULL DEFAULT 'None',
                    serum_treatment {T(50)} NOT NULL DEFAULT 'None',
                    label {TMax},
                    created_date {TMax} NOT NULL,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE,
                    FOREIGN KEY (panel_id) REFERENCES panels(panel_id) ON DELETE CASCADE,
                    UNIQUE (specimen_id, panel_id, cell_treatment, serum_treatment)
                )");
            ExecNonQuery($@"
                CREATE TABLE reactions (
                    reaction_id INT IDENTITY(1,1) PRIMARY KEY,
                    run_id INT NOT NULL,
                    cell_number {T(50)} NOT NULL,
                    ""IS"" {TMax} DEFAULT 'NT',
                    C37 {TMax} DEFAULT 'NT',
                    AHG {TMax} DEFAULT 'NT',
                    CC {TMax} DEFAULT 'NT',
                    extra_phases {TMax},
                    FOREIGN KEY (run_id) REFERENCES panel_runs(run_id) ON DELETE CASCADE,
                    UNIQUE (run_id, cell_number)
                )");
            ExecNonQuery($@"
                CREATE TABLE rules (
                    rule_id INT IDENTITY(1,1) PRIMARY KEY,
                    name {TMax} NOT NULL,
                    description {TMax},
                    antibody {TMax} NOT NULL,
                    exception_antigen {TMax},
                    heterozygous_ok INT DEFAULT 0,
                    min_ruleout_count INT DEFAULT 3,
                    separation_exempt INT NOT NULL DEFAULT 0,
                    separation_exempt_from {TMax}
                )");
            ExecNonQuery($@"
                CREATE TABLE panel_extra_antigens (
                    panel_id INT NOT NULL,
                    antigen_name {T(50)} NOT NULL,
                    PRIMARY KEY (panel_id, antigen_name),
                    FOREIGN KEY (panel_id) REFERENCES panels(panel_id) ON DELETE CASCADE
                )");
            ExecNonQuery($@"
                CREATE TABLE panel_cell_extra_antigens (
                    cell_id INT NOT NULL,
                    antigen_name {T(50)} NOT NULL,
                    value {T(32)} NOT NULL DEFAULT '-',
                    PRIMARY KEY (cell_id, antigen_name),
                    FOREIGN KEY (cell_id) REFERENCES panel_cells(id) ON DELETE CASCADE
                )");
            ExecNonQuery($@"
                CREATE TABLE panel_antigen_order (
                    panel_id INT NOT NULL,
                    antigen_name {T(50)} NOT NULL,
                    sort_index INT NOT NULL,
                    PRIMARY KEY (panel_id, antigen_name),
                    FOREIGN KEY (panel_id) REFERENCES panels(panel_id) ON DELETE CASCADE
                )");
            ExecNonQuery($@"
                CREATE TABLE audit_events (
                    id BIGINT IDENTITY(1,1) PRIMARY KEY,
                    occurred_at_utc {TMax} NOT NULL,
                    operator {TMax} NOT NULL,
                    action {TMax} NOT NULL,
                    entity_type {T(100)},
                    entity_id {T(700)},
                    reason {TMax},
                    before_json {TMax},
                    after_json {TMax}
                )");
            ExecNonQuery("CREATE INDEX ix_audit_entity ON audit_events(entity_type, entity_id)");
            ExecNonQuery($@"
                CREATE TABLE analysis_snapshots (
                    id INT IDENTITY(1,1) PRIMARY KEY,
                    specimen_id {KeyText} NOT NULL,
                    analyzed_at_utc {TMax} NOT NULL,
                    software_version {TMax} NOT NULL,
                    settings_json {TMax} NOT NULL,
                    input_fingerprint {TMax} NOT NULL,
                    ruled_out_json {TMax},
                    suspected_json {TMax},
                    acs_json {TMax},
                    rule_engine_version {TMax},
                    rules_json {TMax},
                    analyzed_by {TMax},
                    absorption_json {TMax},
                    additional_testing_json {TMax},
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");
            ExecNonQuery($@"
                CREATE TABLE patients (
                    mrn {T(64)} NOT NULL PRIMARY KEY CHECK (LEN(mrn) BETWEEN 1 AND 64),
                    name {TMax},
                    date_of_birth {TMax},
                    blood_bank_comments {TMax},
                    transfusion_requirements {TMax},
                    updated_at {TMax},
                    antigen_negative {TMax},
                    hpc_transplant {TMax} NOT NULL DEFAULT 'none',
                    hpc_transplant_date {TMax},
                    sex {T(16)} NOT NULL DEFAULT 'unknown' CHECK (sex IN ('unknown','female','male','other'))
                )");
            ExecNonQuery($@"
                CREATE TABLE users (
                    login NVARCHAR(128) COLLATE {SqlServerSql.CaseInsensitiveCollation} NOT NULL PRIMARY KEY CHECK (LEN(login) BETWEEN 1 AND 128),
                    initials {TMax} NOT NULL CHECK (LEN(initials) BETWEEN 1 AND 12),
                    name {TMax},
                    role {T(32)} NOT NULL CONSTRAINT ck_users_role CHECK (role IN ('technologist','supervisor','administrator','readonly')),
                    active INT NOT NULL DEFAULT 1
                )");
        }

        /// <summary>SQL Server migration 2: hash-chain columns, the chain head, and chaining any existing entries.</summary>
        private void SqlServerAuditHashChain()
        {
            ExecNonQuery($"ALTER TABLE audit_events ADD prev_hash {TMax} NULL, row_hash {TMax} NULL");
            ExecNonQuery($@"
                CREATE TABLE {SqlServerAuditHeadTable} (
                    id INT NOT NULL PRIMARY KEY CHECK (id = 1),
                    last_id BIGINT NOT NULL
                )");
            ExecNonQuery($"INSERT INTO {SqlServerAuditHeadTable} (id, last_id) SELECT 1, COALESCE(MAX(id), 0) FROM audit_events");
            ChainUnhashedAuditEntries();
        }

        /// <summary>SQL Server migration 3: the Medical Director role and role_permissions with the default grants.</summary>
        private void SqlServerRolePermissions()
        {
            ExecNonQuery("ALTER TABLE users DROP CONSTRAINT ck_users_role");
            ExecNonQuery("ALTER TABLE users ADD CONSTRAINT ck_users_role CHECK (role IN ('technologist','supervisor','medical_director','administrator','readonly'))");
            ExecNonQuery($@"
                CREATE TABLE role_permissions (
                    role {T(32)} NOT NULL CHECK (role IN ('technologist','supervisor','medical_director','administrator','readonly')),
                    permission {T(64)} NOT NULL CHECK (LEN(permission) BETWEEN 1 AND 64),
                    PRIMARY KEY (role, permission)
                )");
            _rolePermissions = null;
            InsertRolePermissions(RolePermissionMatrix.Defaults);
        }

        /// <summary>SQL Server migration 4: titer results.</summary>
        private void SqlServerTiterResults()
        {
            ExecNonQuery($@"
                CREATE TABLE specimen_titers (
                    id INT IDENTITY(1,1) PRIMARY KEY,
                    specimen_id {KeyText} NOT NULL,
                    antibody {TMax} NOT NULL CHECK (LEN(antibody) BETWEEN 6 AND 40),
                    method {TMax} NOT NULL CHECK (LEN(method) BETWEEN 1 AND 40),
                    titer INT NOT NULL CHECK (titer BETWEEN 1 AND 4096),
                    score INT CHECK (score IS NULL OR score BETWEEN 0 AND 300),
                    tested_on {TMax} NOT NULL,
                    notes {TMax},
                    recorded_by {TMax} NOT NULL,
                    recorded_at {TMax} NOT NULL,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");
            ExecNonQuery("CREATE INDEX ix_specimen_titers_specimen ON specimen_titers(specimen_id)");
        }

        /// <summary>SQL Server migration 9: row versions, bumped by triggers on every update.</summary>
        private void SqlServerRowVersions()
        {
            ExecNonQuery("ALTER TABLE specimens ADD row_version INT NOT NULL CONSTRAINT df_specimens_row_version DEFAULT 0");
            ExecNonQuery("ALTER TABLE panel_cells ADD row_version INT NOT NULL CONSTRAINT df_panel_cells_row_version DEFAULT 0");
            ExecNonQuery(@"
                CREATE TRIGGER trg_specimens_row_version ON specimens AFTER UPDATE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF TRIGGER_NESTLEVEL(@@PROCID) > 1 OR UPDATE(row_version) RETURN;
                    UPDATE s SET row_version = s.row_version + 1
                    FROM specimens s JOIN inserted i ON i.accession_number = s.accession_number;
                END");
            ExecNonQuery(@"
                CREATE TRIGGER trg_panel_cells_row_version ON panel_cells AFTER UPDATE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF TRIGGER_NESTLEVEL(@@PROCID) > 1 OR UPDATE(row_version) RETURN;
                    UPDATE c SET row_version = c.row_version + 1
                    FROM panel_cells c JOIN inserted i ON i.id = c.id;
                END");
        }
    }
}

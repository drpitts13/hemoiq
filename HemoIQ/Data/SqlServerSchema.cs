using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;

namespace HemoIQ.Data
{
    /// <summary>
    /// The SQL Server schema: the final shape of the SQLite schema that <see cref="DatabaseService"/>
    /// builds through its migrations, plus the tables only a shared database needs. SQLite reaches
    /// its shape by migrating old files; SQL Server databases are new, so they are created at the
    /// current shape and carry a version for later changes. <c>SchemaParityTests</c> fails when a
    /// column is added to one provider and not the other.
    /// </summary>
    public static class SqlServerSchema
    {
        /// <summary>Raise when the SQL Server schema changes, and add the upgrade step to <see cref="Upgrades"/>.</summary>
        public const int CurrentVersion = 1;

        private static readonly string Bin = SqlServerDialect.CaseSensitiveCollation;
        private static readonly string Ci = SqlServerDialect.CaseInsensitiveCollation;

        /// <summary>Text compared exactly, like SQLite (antigen names are case-sensitive).</summary>
        private static string T(int length) => $"NVARCHAR({length}) COLLATE {Bin}";
        private static string TMax => $"NVARCHAR(MAX) COLLATE {Bin}";

        /// <summary>Tables that exist only on SQL Server.</summary>
        public static readonly IReadOnlyList<string> SqlServerOnlyTables = new[] { "schema_info", "lab_settings", "import_artifacts" };

        public static IReadOnlyList<string> CreateStatements()
        {
            var antigenCols = string.Join(",\n    ",
                AntigenMapper.AllColumns.Select(c => $"{c} {TMax} DEFAULT '-'"));

            return new[]
            {
                $@"CREATE TABLE schema_info (
    id INT NOT NULL PRIMARY KEY CHECK (id = 1),
    version INT NOT NULL,
    created_at_utc {T(40)} NOT NULL)",

                $@"CREATE TABLE specimens (
    accession_number {T(200)} NOT NULL PRIMARY KEY,
    type {TMax} NOT NULL DEFAULT 'serum',
    expiration_date {TMax},
    created_date {TMax} NOT NULL,
    reactions_updated_at {TMax},
    last_analyzed_at {TMax},
    is_active BIGINT NOT NULL DEFAULT 1,
    notes {TMax},
    phenotype {TMax},
    previous_antibodies {TMax},
    dat_result {TMax},
    genotype {TMax},
    transfusion_status {T(16)} NOT NULL DEFAULT 'unknown' CHECK (transfusion_status IN ('unknown','none','transfused')),
    last_transfusion_date {TMax},
    transfusion_products {TMax},
    transfusion_units BIGINT,
    dat_igg {TMax},
    dat_c3 {TMax},
    hemolysis {TMax},
    mrn {T(64)},
    pregnancy_status {T(16)} NOT NULL DEFAULT 'unknown' CHECK (pregnancy_status IN ('unknown','none','pregnant','recent')),
    pregnancy_end_date {TMax},
    rhig_date {TMax},
    collected_at {TMax},
    received_at {TMax},
    collector {T(128)},
    collection_location {T(128)},
    ordering_location {T(128)},
    ordering_provider {T(128)},
    source_accession {T(200)},
    encounter_number {T(64)},
    final_antibodies {TMax},
    final_comment {TMax},
    identified_by {TMax},
    identified_at {TMax},
    reviewed_by {TMax},
    reviewed_at {TMax},
    cancelled_at {TMax},
    cancel_reason {TMax})",

                $@"CREATE TABLE specimen_antibodies (
    id BIGINT IDENTITY(1,1) PRIMARY KEY,
    specimen_id {T(200)} NOT NULL REFERENCES specimens(accession_number) ON DELETE CASCADE,
    antibody {TMax} NOT NULL,
    probability FLOAT NOT NULL)",

                $@"CREATE TABLE specimen_ruleouts (
    id BIGINT IDENTITY(1,1) PRIMARY KEY,
    specimen_id {T(200)} NOT NULL REFERENCES specimens(accession_number) ON DELETE CASCADE,
    antibody {TMax} NOT NULL,
    ruleout_count BIGINT NOT NULL DEFAULT 0)",

                $@"CREATE TABLE panels (
    panel_id BIGINT IDENTITY(1,1) PRIMARY KEY,
    name {TMax} NOT NULL,
    lot_number {T(200)},
    vendor {T(200)},
    num_cells BIGINT NOT NULL,
    expiration_date {TMax},
    include_ac BIGINT DEFAULT 0,
    start_cell BIGINT NOT NULL DEFAULT 1,
    is_active BIGINT NOT NULL DEFAULT 1,
    catalog_number {TMax},
    product_line {TMax},
    enzyme_treated BIGINT NOT NULL DEFAULT 0,
    source_url {TMax},
    source_format {TMax},
    imported_at {TMax},
    special_notes {TMax},
    source_sha256 {TMax},
    source_artifact_path {TMax})",

                $@"CREATE TABLE panel_cells (
    id BIGINT IDENTITY(1,1) PRIMARY KEY,
    panel_id BIGINT NOT NULL REFERENCES panels(panel_id) ON DELETE CASCADE,
    cell_number {T(32)} NOT NULL,
    {antigenCols},
    donor_id {TMax},
    rh_phenotype {TMax},
    special_types {TMax})",

                $@"CREATE TABLE specimen_panels (
    id BIGINT IDENTITY(1,1) PRIMARY KEY,
    specimen_id {T(200)} NOT NULL REFERENCES specimens(accession_number) ON DELETE CASCADE,
    panel_id BIGINT NOT NULL REFERENCES panels(panel_id) ON DELETE CASCADE,
    CONSTRAINT uq_specimen_panels UNIQUE (specimen_id, panel_id))",

                $@"CREATE TABLE panel_runs (
    run_id BIGINT IDENTITY(1,1) PRIMARY KEY,
    specimen_id {T(200)} NOT NULL REFERENCES specimens(accession_number) ON DELETE CASCADE,
    panel_id BIGINT NOT NULL REFERENCES panels(panel_id) ON DELETE CASCADE,
    cell_treatment {T(32)} NOT NULL DEFAULT 'None',
    serum_treatment {T(32)} NOT NULL DEFAULT 'None',
    label {TMax},
    created_date {TMax} NOT NULL,
    CONSTRAINT uq_panel_runs UNIQUE (specimen_id, panel_id, cell_treatment, serum_treatment))",

                $@"CREATE TABLE reactions (
    reaction_id BIGINT IDENTITY(1,1) PRIMARY KEY,
    run_id BIGINT NOT NULL REFERENCES panel_runs(run_id) ON DELETE CASCADE,
    cell_number {T(32)} NOT NULL,
    ""IS"" {TMax} DEFAULT 'NT',
    C37 {TMax} DEFAULT 'NT',
    AHG {TMax} DEFAULT 'NT',
    CC {TMax} DEFAULT 'NT',
    extra_phases {TMax},
    CONSTRAINT uq_reactions UNIQUE (run_id, cell_number))",

                $@"CREATE TABLE rules (
    rule_id BIGINT IDENTITY(1,1) PRIMARY KEY,
    name {TMax} NOT NULL,
    description {TMax},
    antibody {TMax} NOT NULL,
    exception_antigen {TMax},
    heterozygous_ok BIGINT DEFAULT 0,
    min_ruleout_count BIGINT DEFAULT 3,
    separation_exempt BIGINT NOT NULL DEFAULT 0,
    separation_exempt_from {TMax})",

                $@"CREATE TABLE patients (
    mrn {T(64)} NOT NULL PRIMARY KEY CHECK (LEN(mrn) BETWEEN 1 AND 64),
    name {TMax},
    date_of_birth {TMax},
    blood_bank_comments {TMax},
    transfusion_requirements {TMax},
    updated_at {TMax},
    antigen_negative {TMax},
    hpc_transplant {TMax} NOT NULL DEFAULT 'none',
    hpc_transplant_date {TMax},
    sex {T(16)} NOT NULL DEFAULT 'unknown' CHECK (sex IN ('unknown','female','male','other')))",

                $@"CREATE TABLE panel_extra_antigens (
    panel_id BIGINT NOT NULL REFERENCES panels(panel_id) ON DELETE CASCADE,
    antigen_name {T(64)} NOT NULL,
    PRIMARY KEY (panel_id, antigen_name))",

                $@"CREATE TABLE panel_cell_extra_antigens (
    cell_id BIGINT NOT NULL REFERENCES panel_cells(id) ON DELETE CASCADE,
    antigen_name {T(64)} NOT NULL,
    value {TMax} NOT NULL DEFAULT '-',
    PRIMARY KEY (cell_id, antigen_name))",

                $@"CREATE TABLE panel_antigen_order (
    panel_id BIGINT NOT NULL REFERENCES panels(panel_id) ON DELETE CASCADE,
    antigen_name {T(64)} NOT NULL,
    sort_index BIGINT NOT NULL,
    PRIMARY KEY (panel_id, antigen_name))",

                $@"CREATE TABLE audit_events (
    id BIGINT IDENTITY(1,1) PRIMARY KEY,
    occurred_at_utc {TMax} NOT NULL,
    operator {TMax} NOT NULL,
    action {TMax} NOT NULL,
    entity_type {T(64)},
    entity_id {T(200)},
    reason {TMax},
    before_json {TMax},
    after_json {TMax})",

                $@"CREATE TABLE analysis_snapshots (
    id BIGINT IDENTITY(1,1) PRIMARY KEY,
    specimen_id {T(200)} NOT NULL REFERENCES specimens(accession_number) ON DELETE CASCADE,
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
    additional_testing_json {TMax})",

                $@"CREATE TABLE users (
    login NVARCHAR(128) COLLATE {Ci} NOT NULL PRIMARY KEY CHECK (LEN(login) BETWEEN 1 AND 128),
    initials {T(12)} NOT NULL CHECK (LEN(initials) BETWEEN 1 AND 12),
    name {TMax},
    role {T(16)} NOT NULL CHECK (role IN ('technologist','supervisor','administrator','readonly')),
    active BIGINT NOT NULL DEFAULT 1)",

                RecordLeasesTable(sqlServer: true),

                $@"CREATE TABLE lab_settings (
    id INT NOT NULL PRIMARY KEY CHECK (id = 1),
    version BIGINT NOT NULL,
    settings_json {TMax} NOT NULL,
    updated_at_utc {T(40)} NOT NULL,
    updated_by {T(128)} NOT NULL)",

                $@"CREATE TABLE import_artifacts (
    sha256 {T(64)} NOT NULL PRIMARY KEY,
    file_name {T(260)} NOT NULL,
    content VARBINARY(MAX) NOT NULL,
    stored_at_utc {T(40)} NOT NULL)",

                "CREATE INDEX ix_audit_entity ON audit_events(entity_type, entity_id)",
                "CREATE INDEX ix_specimens_mrn ON specimens(mrn)",
                "CREATE INDEX ix_specimens_source ON specimens(source_accession)",
                "CREATE INDEX ix_specimens_encounter ON specimens(encounter_number)",
                "CREATE INDEX ix_specimen_antibodies_specimen ON specimen_antibodies(specimen_id)",
                "CREATE INDEX ix_specimen_ruleouts_specimen ON specimen_ruleouts(specimen_id)",
                "CREATE INDEX ix_panel_cells_panel ON panel_cells(panel_id)",
                "CREATE INDEX ix_snapshots_specimen ON analysis_snapshots(specimen_id)",
            };
        }

        /// <summary>
        /// Who is working on which investigation, and its revision. Shared by both providers; see
        /// DatabaseService.GuardSpecimenWrite.
        /// </summary>
        public static string RecordLeasesTable(bool sqlServer)
        {
            string Key(int n) => sqlServer ? T(n) : "TEXT";
            var Text = sqlServer ? TMax : "TEXT";
            var Int = sqlServer ? "BIGINT" : "INTEGER";
            var ifNotExists = sqlServer ? "" : "IF NOT EXISTS ";
            return $@"CREATE TABLE {ifNotExists}record_leases (
    entity_type {Key(32)} NOT NULL,
    entity_id {Key(200)} NOT NULL,
    session_id {Key(64)},
    login {Text},
    machine {Text},
    acquired_at_utc {Text},
    renewed_at_utc {Text},
    revision {Int} NOT NULL DEFAULT 0,
    last_writer_session {Key(64)},
    last_writer_login {Text},
    last_writer_machine {Text},
    last_written_at_utc {Text},
    PRIMARY KEY (entity_type, entity_id))";
        }

        /// <summary>Upgrade steps by the version they produce. Version 1 is the initial schema.</summary>
        private static readonly IReadOnlyDictionary<int, string[]> Upgrades = new Dictionary<int, string[]>();

        /// <summary>
        /// Creates the schema in an empty database, or upgrades an older one. Refuses a database whose
        /// schema is newer than this build, so an old workstation cannot write to a newer layout.
        /// </summary>
        public static void Ensure(Func<DbCommand> newCommand, Action<Action> inTransaction)
        {
            int? version;
            using (var cmd = newCommand())
            {
                cmd.CommandText = "SELECT CASE WHEN OBJECT_ID(N'dbo.schema_info', N'U') IS NULL THEN -1 ELSE 0 END";
                var exists = Convert.ToInt64(cmd.ExecuteScalar()) == 0;
                version = null;
                if (exists)
                {
                    cmd.CommandText = "SELECT version FROM schema_info WHERE id = 1";
                    var v = cmd.ExecuteScalar();
                    version = v == null || v == DBNull.Value ? 0 : Convert.ToInt32(v);
                }
            }

            if (version == null)
            {
                using (var check = newCommand())
                {
                    check.CommandText = "SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped = 0";
                    if (Convert.ToInt64(check.ExecuteScalar()) > 0)
                        throw new InvalidOperationException(
                            "The SQL Server database already has tables but no HemoIQ schema record. " +
                            "Point HemoIQ at an empty database or an existing HemoIQ database.");
                }
                inTransaction(() =>
                {
                    foreach (var sql in CreateStatements())
                        Exec(newCommand, sql);
                    using var cmd = newCommand();
                    cmd.CommandText = "INSERT INTO schema_info (id, version, created_at_utc) VALUES (1, $v, $at)";
                    cmd.AddParam("$v", CurrentVersion);
                    cmd.AddParam("$at", DateTime.UtcNow.ToString("o"));
                    cmd.ExecuteNonQuery();
                });
                return;
            }

            if (version > CurrentVersion)
                throw new InvalidOperationException(
                    $"The shared database uses HemoIQ schema version {version}, newer than this workstation's " +
                    $"version {CurrentVersion}. Install the current HemoIQ release on this workstation.");

            for (var next = version.Value + 1; next <= CurrentVersion; next++)
            {
                var steps = Upgrades[next];
                var target = next;
                inTransaction(() =>
                {
                    foreach (var sql in steps) Exec(newCommand, sql);
                    Exec(newCommand, $"UPDATE schema_info SET version = {target} WHERE id = 1");
                });
            }
        }

        private static void Exec(Func<DbCommand> newCommand, string sql)
        {
            using var cmd = newCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
    }
}

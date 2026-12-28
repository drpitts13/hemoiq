using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using HemoIQ.Data.Providers;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>
    /// Clinical workflow records (round 2 #11-19): RhIG doses and anti-CD38 therapy per patient,
    /// adsorbed aliquots of a warm-autoantibody workup, special product requirements, critical-result
    /// calls and second-technologist reviews of the reaction grid. Every write validates, demands
    /// <see cref="Permission.RecordResults"/> and is audited. These records are documentation and
    /// decision-support input; none of them changes or confirms an identification.
    /// </summary>
    public partial class DatabaseService
    {
        private const string ClinicalWorkupMigrationDescription =
            "Clinical workflow (round 2): rhig_doses, patient_medications, adsorption_aliquots, special_product_requirements, critical_result_calls and grid_reviews";
        private const string Minute = "yyyy-MM-dd HH:mm";
        public const int MaxWorkupTextLength = 500;
        public const int MaxWorkupNameLength = 120;

        /// <summary>Migration 10 (SQLite): the clinical workflow tables.</summary>
        private void MigrateClinicalWorkup()
        {
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS rhig_doses (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    mrn TEXT NOT NULL CHECK (length(mrn) BETWEEN 1 AND 64),
                    specimen_id TEXT,
                    dose_date TEXT NOT NULL CHECK (length(dose_date) = 10),
                    dose_ug INTEGER CHECK (dose_ug IS NULL OR dose_ug BETWEEN 1 AND 10000),
                    notes TEXT CHECK (notes IS NULL OR length(notes) <= 500),
                    recorded_by TEXT NOT NULL,
                    recorded_at TEXT NOT NULL
                )");
            ExecNonQuery("CREATE INDEX IF NOT EXISTS ix_rhig_doses_mrn ON rhig_doses(mrn)");
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS patient_medications (
                    mrn TEXT NOT NULL PRIMARY KEY CHECK (length(mrn) BETWEEN 1 AND 64),
                    anti_cd38 INTEGER NOT NULL DEFAULT 0 CHECK (anti_cd38 IN (0, 1)),
                    drug TEXT CHECK (drug IS NULL OR length(drug) <= 120),
                    last_dose_date TEXT,
                    notes TEXT CHECK (notes IS NULL OR length(notes) <= 500),
                    updated_by TEXT NOT NULL,
                    updated_at TEXT NOT NULL
                )");
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS adsorption_aliquots (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    specimen_id TEXT NOT NULL,
                    method TEXT NOT NULL CHECK (method IN ('auto', 'allo')),
                    adsorbing_cells TEXT NOT NULL CHECK (length(adsorbing_cells) BETWEEN 1 AND 120),
                    adsorbing_antigens TEXT NOT NULL DEFAULT '',
                    adsorptions INTEGER NOT NULL DEFAULT 1 CHECK (adsorptions BETWEEN 1 AND 6),
                    run_id INTEGER,
                    prepared_on TEXT NOT NULL,
                    notes TEXT CHECK (notes IS NULL OR length(notes) <= 500),
                    recorded_by TEXT NOT NULL,
                    recorded_at TEXT NOT NULL,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");
            ExecNonQuery("CREATE INDEX IF NOT EXISTS ix_adsorption_aliquots_specimen ON adsorption_aliquots(specimen_id)");
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS special_product_requirements (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    mrn TEXT NOT NULL CHECK (length(mrn) BETWEEN 1 AND 64),
                    product TEXT NOT NULL CHECK (product IN ('irradiated', 'cmv_safe', 'washed', 'hbs_negative', 'iga_deficient', 'volume_reduced', 'other')),
                    detail TEXT CHECK (detail IS NULL OR length(detail) <= 120),
                    added_by TEXT NOT NULL,
                    added_at TEXT NOT NULL
                )");
            ExecNonQuery("CREATE INDEX IF NOT EXISTS ix_special_product_requirements_mrn ON special_product_requirements(mrn)");
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS critical_result_calls (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    specimen_id TEXT NOT NULL,
                    antibodies TEXT NOT NULL CHECK (length(antibodies) BETWEEN 1 AND 200),
                    notified_person TEXT NOT NULL CHECK (length(notified_person) BETWEEN 1 AND 120),
                    called_at TEXT NOT NULL,
                    called_by TEXT NOT NULL,
                    read_back INTEGER NOT NULL CHECK (read_back IN (0, 1)),
                    notes TEXT CHECK (notes IS NULL OR length(notes) <= 500),
                    recorded_at TEXT NOT NULL,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");
            ExecNonQuery("CREATE INDEX IF NOT EXISTS ix_critical_result_calls_specimen ON critical_result_calls(specimen_id)");
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS grid_reviews (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    specimen_id TEXT NOT NULL,
                    reviewed_by TEXT NOT NULL,
                    reviewed_at TEXT NOT NULL,
                    grid_hash TEXT NOT NULL CHECK (length(grid_hash) = 64),
                    grid_snapshot TEXT NOT NULL,
                    outcome TEXT NOT NULL CHECK (outcome IN ('verified', 'discrepant')),
                    discrepancies TEXT NOT NULL DEFAULT '',
                    notes TEXT CHECK (notes IS NULL OR length(notes) <= 500),
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");
            ExecNonQuery("CREATE INDEX IF NOT EXISTS ix_grid_reviews_specimen ON grid_reviews(specimen_id)");
        }

        /// <summary>Migration 10 (SQL Server): the same tables as <see cref="MigrateClinicalWorkup"/>.</summary>
        private void SqlServerClinicalWorkup()
        {
            var mrn = T(64);
            ExecNonQuery($@"
                CREATE TABLE rhig_doses (
                    id INT IDENTITY(1,1) PRIMARY KEY,
                    mrn {mrn} NOT NULL CHECK (LEN(mrn) BETWEEN 1 AND 64),
                    specimen_id {KeyText},
                    dose_date {T(10)} NOT NULL CHECK (LEN(dose_date) = 10),
                    dose_ug INT CHECK (dose_ug IS NULL OR dose_ug BETWEEN 1 AND 10000),
                    notes {TMax} CHECK (notes IS NULL OR LEN(notes) <= 500),
                    recorded_by {TMax} NOT NULL,
                    recorded_at {TMax} NOT NULL
                )");
            ExecNonQuery("CREATE INDEX ix_rhig_doses_mrn ON rhig_doses(mrn)");
            ExecNonQuery($@"
                CREATE TABLE patient_medications (
                    mrn {mrn} NOT NULL PRIMARY KEY CHECK (LEN(mrn) BETWEEN 1 AND 64),
                    anti_cd38 INT NOT NULL DEFAULT 0 CHECK (anti_cd38 IN (0, 1)),
                    drug {TMax} CHECK (drug IS NULL OR LEN(drug) <= 120),
                    last_dose_date {TMax},
                    notes {TMax} CHECK (notes IS NULL OR LEN(notes) <= 500),
                    updated_by {TMax} NOT NULL,
                    updated_at {TMax} NOT NULL
                )");
            ExecNonQuery($@"
                CREATE TABLE adsorption_aliquots (
                    id INT IDENTITY(1,1) PRIMARY KEY,
                    specimen_id {KeyText} NOT NULL,
                    method {T(8)} NOT NULL CHECK (method IN ('auto', 'allo')),
                    adsorbing_cells {TMax} NOT NULL CHECK (LEN(adsorbing_cells) BETWEEN 1 AND 120),
                    adsorbing_antigens {TMax} NOT NULL DEFAULT '',
                    adsorptions INT NOT NULL DEFAULT 1 CHECK (adsorptions BETWEEN 1 AND 6),
                    run_id INT,
                    prepared_on {TMax} NOT NULL,
                    notes {TMax} CHECK (notes IS NULL OR LEN(notes) <= 500),
                    recorded_by {TMax} NOT NULL,
                    recorded_at {TMax} NOT NULL,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");
            ExecNonQuery("CREATE INDEX ix_adsorption_aliquots_specimen ON adsorption_aliquots(specimen_id)");
            ExecNonQuery($@"
                CREATE TABLE special_product_requirements (
                    id INT IDENTITY(1,1) PRIMARY KEY,
                    mrn {mrn} NOT NULL CHECK (LEN(mrn) BETWEEN 1 AND 64),
                    product {T(16)} NOT NULL CHECK (product IN ('irradiated', 'cmv_safe', 'washed', 'hbs_negative', 'iga_deficient', 'volume_reduced', 'other')),
                    detail {TMax} CHECK (detail IS NULL OR LEN(detail) <= 120),
                    added_by {TMax} NOT NULL,
                    added_at {TMax} NOT NULL
                )");
            ExecNonQuery("CREATE INDEX ix_special_product_requirements_mrn ON special_product_requirements(mrn)");
            ExecNonQuery($@"
                CREATE TABLE critical_result_calls (
                    id INT IDENTITY(1,1) PRIMARY KEY,
                    specimen_id {KeyText} NOT NULL,
                    antibodies {TMax} NOT NULL CHECK (LEN(antibodies) BETWEEN 1 AND 200),
                    notified_person {TMax} NOT NULL CHECK (LEN(notified_person) BETWEEN 1 AND 120),
                    called_at {TMax} NOT NULL,
                    called_by {TMax} NOT NULL,
                    read_back INT NOT NULL CHECK (read_back IN (0, 1)),
                    notes {TMax} CHECK (notes IS NULL OR LEN(notes) <= 500),
                    recorded_at {TMax} NOT NULL,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");
            ExecNonQuery("CREATE INDEX ix_critical_result_calls_specimen ON critical_result_calls(specimen_id)");
            ExecNonQuery($@"
                CREATE TABLE grid_reviews (
                    id INT IDENTITY(1,1) PRIMARY KEY,
                    specimen_id {KeyText} NOT NULL,
                    reviewed_by {TMax} NOT NULL,
                    reviewed_at {TMax} NOT NULL,
                    grid_hash {T(64)} NOT NULL CHECK (LEN(grid_hash) = 64),
                    grid_snapshot {TMax} NOT NULL,
                    outcome {T(16)} NOT NULL CHECK (outcome IN ('verified', 'discrepant')),
                    discrepancies {TMax} NOT NULL DEFAULT '',
                    notes {TMax} CHECK (notes IS NULL OR LEN(notes) <= 500),
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");
            ExecNonQuery("CREATE INDEX ix_grid_reviews_specimen ON grid_reviews(specimen_id)");
        }

        // ── Shared validation ─────────────────────────────────────────────────

        private static string? CleanOptional(string? text, int max, string label)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var t = text.Trim();
            if (t.Length > max) throw new ArgumentException($"{label} is longer than {max} characters.");
            return t;
        }

        private static string CleanRequired(string? text, int max, string label)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException($"{label} is required.");
            return CleanOptional(text, max, label)!;
        }

        /// <summary>A yyyy-MM-dd day that is not in the future; null when blank and not required.</summary>
        private static string? CleanDay(string? text, string label, bool required)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                if (required) throw new ArgumentException($"{label} is required.");
                return null;
            }
            if (!DateTime.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                throw new ArgumentException($"{label} '{text}' is not a valid date.");
            if (d.Date > DateTime.Today)
                throw new ArgumentException($"{label} cannot be in the future.");
            return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        private static string RequireMrn(string? mrn) =>
            PatientHistory.NormalizeMrn(mrn) is string key && key.Length <= 64
                ? key
                : throw new ArgumentException("An MRN (1–64 characters) is required: these records belong to the patient.");

        private Specimen RequireOpenSpecimen(string specimenId)
        {
            var s = GetSpecimen(specimenId) ?? throw new ArgumentException($"Specimen {specimenId} not found.");
            if (s.IsCancelled) throw new RecordLockedException(s.AccessionNumber, cancelled: true);
            return s;
        }

        private static string NowMinute() => DateTime.Now.ToString(Minute, CultureInfo.InvariantCulture);

        // ── RhIG doses (#12) ──────────────────────────────────────────────────

        /// <summary>RhIG doses recorded for the patient, oldest first.</summary>
        public List<RhigDose> GetRhigDoses(string? mrn)
        {
            var list = new List<RhigDose>();
            if (PatientHistory.NormalizeMrn(mrn) is not string key) return list;
            using var cmd = CreateCommand();
            cmd.CommandText = @"SELECT id, mrn, specimen_id, dose_date, dose_ug, notes, recorded_by, recorded_at
                                FROM rhig_doses WHERE mrn = $mrn ORDER BY dose_date, id";
            cmd.Parameters.AddWithValue("$mrn", key);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new RhigDose
                {
                    Id = r.GetInt32(0),
                    Mrn = r.GetString(1),
                    SpecimenId = r.IsDBNull(2) ? null : r.GetString(2),
                    DoseDate = r.GetString(3),
                    DoseMicrograms = r.IsDBNull(4) ? null : r.GetInt32(4),
                    Notes = r.IsDBNull(5) ? null : r.GetString(5),
                    RecordedBy = r.GetString(6),
                    RecordedAt = r.GetString(7),
                });
            return list;
        }

        /// <summary>
        /// Records an RhIG dose for the patient (date not in the future, dose 1–10,000 µg or blank).
        /// Audited (<c>add_rhig_dose</c>); returns the new id.
        /// </summary>
        public int AddRhigDose(RhigDose dose)
        {
            EnsureCanRecord();
            ArgumentNullException.ThrowIfNull(dose);
            var key = RequireMrn(dose.Mrn);
            var date = CleanDay(dose.DoseDate, "RhIG dose date", required: true)!;
            if (dose.DoseMicrograms is int ug && (ug < 1 || ug > 10000))
                throw new ArgumentException("The RhIG dose must be 1–10,000 µg, or blank when not recorded.");
            var notes = CleanOptional(dose.Notes, MaxWorkupTextLength, "Notes");
            var specimen = string.IsNullOrWhiteSpace(dose.SpecimenId) ? null : dose.SpecimenId.Trim();
            int id;
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    INSERT INTO rhig_doses (mrn, specimen_id, dose_date, dose_ug, notes, recorded_by, recorded_at)
                    VALUES ($mrn, $sid, $date, $ug, $notes, $by, $at);
                    SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$mrn", key);
                cmd.Parameters.AddWithValue("$sid", (object?)specimen ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$date", date);
                cmd.Parameters.AddWithValue("$ug", (object?)dose.DoseMicrograms ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$notes", (object?)notes ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$by", Session.CurrentLogin);
                cmd.Parameters.AddWithValue("$at", NowMinute());
                id = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            AppendAudit("add_rhig_dose", "patient", key, null, null,
                JsonSerializer.Serialize(new { id, specimen, doseDate = date, doseMicrograms = dose.DoseMicrograms, notes }));
            return id;
        }

        /// <summary>Deletes a recorded RhIG dose with a reason. Audited (<c>delete_rhig_dose</c>).</summary>
        public void DeleteRhigDose(int id, string reason)
        {
            EnsureCanRecord();
            if (string.IsNullOrWhiteSpace(reason))
                throw new ReasonRequiredException("Enter the reason for deleting this RhIG dose.", new[] { "rhig" });
            string mrn, date;
            int? ug;
            using (var q = CreateCommand())
            {
                q.CommandText = "SELECT mrn, dose_date, dose_ug FROM rhig_doses WHERE id = $id";
                q.Parameters.AddWithValue("$id", id);
                using var r = q.ExecuteReader();
                if (!r.Read()) throw new ArgumentException($"RhIG dose {id} not found.");
                mrn = r.GetString(0);
                date = r.GetString(1);
                ug = r.IsDBNull(2) ? null : r.GetInt32(2);
            }
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = "DELETE FROM rhig_doses WHERE id = $id";
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
            AppendAudit("delete_rhig_dose", "patient", mrn, reason.Trim(),
                JsonSerializer.Serialize(new { id, doseDate = date, doseMicrograms = ug }), null);
        }

        // ── Anti-CD38 therapy (#13) ───────────────────────────────────────────

        /// <summary>The patient's medication flags, or null when none were recorded.</summary>
        public PatientMedication? GetPatientMedication(string? mrn)
        {
            if (PatientHistory.NormalizeMrn(mrn) is not string key) return null;
            using var cmd = CreateCommand();
            cmd.CommandText = @"SELECT mrn, anti_cd38, drug, last_dose_date, notes, updated_by, updated_at
                                FROM patient_medications WHERE mrn = $mrn";
            cmd.Parameters.AddWithValue("$mrn", key);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            return new PatientMedication
            {
                Mrn = r.GetString(0),
                AntiCd38 = Convert.ToInt64(r.GetValue(1), CultureInfo.InvariantCulture) != 0,
                Drug = r.IsDBNull(2) ? null : r.GetString(2),
                LastDoseDate = r.IsDBNull(3) ? null : r.GetString(3),
                Notes = r.IsDBNull(4) ? null : r.GetString(4),
                UpdatedBy = r.GetString(5),
                UpdatedAt = r.GetString(6),
            };
        }

        /// <summary>
        /// Saves the patient's anti-CD38 therapy flag, drug and last dose. A save that changes nothing
        /// writes nothing. Audited (<c>update_patient_medication</c>) with before and after values.
        /// </summary>
        public void SavePatientMedication(PatientMedication medication)
        {
            EnsureCanRecord();
            ArgumentNullException.ThrowIfNull(medication);
            var key = RequireMrn(medication.Mrn);
            var drug = CleanOptional(medication.Drug, MaxWorkupNameLength, "Drug");
            var last = CleanDay(medication.LastDoseDate, "Last dose date", required: false);
            var notes = CleanOptional(medication.Notes, MaxWorkupTextLength, "Notes");
            if (medication.AntiCd38 && drug == null) drug = "daratumumab";
            RunInTransaction(() =>
            {
                var before = GetPatientMedication(key);
                if (before != null && before.AntiCd38 == medication.AntiCd38 && before.Drug == drug &&
                    before.LastDoseDate == last && before.Notes == notes) return;
                using (var cmd = CreateCommand())
                {
                    cmd.CommandText = before == null
                        ? @"INSERT INTO patient_medications (mrn, anti_cd38, drug, last_dose_date, notes, updated_by, updated_at)
                            VALUES ($mrn, $cd38, $drug, $last, $notes, $by, $at)"
                        : @"UPDATE patient_medications SET anti_cd38 = $cd38, drug = $drug, last_dose_date = $last,
                            notes = $notes, updated_by = $by, updated_at = $at WHERE mrn = $mrn";
                    cmd.Parameters.AddWithValue("$mrn", key);
                    cmd.Parameters.AddWithValue("$cd38", medication.AntiCd38 ? 1 : 0);
                    cmd.Parameters.AddWithValue("$drug", (object?)drug ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$last", (object?)last ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$notes", (object?)notes ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$by", Session.CurrentLogin);
                    cmd.Parameters.AddWithValue("$at", NowMinute());
                    cmd.ExecuteNonQuery();
                }
                AppendAudit("update_patient_medication", "patient", key, null,
                    before == null ? null : JsonSerializer.Serialize(new { antiCd38 = before.AntiCd38, drug = before.Drug, lastDose = before.LastDoseDate, notes = before.Notes }),
                    JsonSerializer.Serialize(new { antiCd38 = medication.AntiCd38, drug, lastDose = last, notes }));
            });
        }

        // ── Adsorbed aliquots (#11) ───────────────────────────────────────────

        /// <summary>Adsorbed aliquots prepared from the specimen, oldest first.</summary>
        public List<AdsorptionAliquot> GetAdsorptionAliquots(string specimenId)
        {
            var list = new List<AdsorptionAliquot>();
            using var cmd = CreateCommand();
            cmd.CommandText = @"SELECT id, specimen_id, method, adsorbing_cells, adsorbing_antigens, adsorptions, run_id,
                                       prepared_on, notes, recorded_by, recorded_at
                                FROM adsorption_aliquots WHERE specimen_id = $sid ORDER BY prepared_on, id";
            cmd.Parameters.AddWithValue("$sid", specimenId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new AdsorptionAliquot
                {
                    Id = r.GetInt32(0),
                    SpecimenId = r.GetString(1),
                    Method = r.GetString(2),
                    AdsorbingCells = r.GetString(3),
                    AdsorbingAntigens = r.GetString(4),
                    Adsorptions = r.GetInt32(5),
                    RunId = r.IsDBNull(6) ? null : r.GetInt32(6),
                    PreparedOn = r.GetString(7),
                    Notes = r.IsDBNull(8) ? null : r.GetString(8),
                    RecordedBy = r.GetString(9),
                    RecordedAt = r.GetString(10),
                });
            return list;
        }

        /// <summary>
        /// Records an adsorbed aliquot: method, adsorbing cells and their antigens, number of
        /// adsorptions (1–6), and optionally the panel run tested with it (a run of this specimen).
        /// Refused on a cancelled investigation. Audited (<c>add_adsorption_aliquot</c>).
        /// </summary>
        public int AddAdsorptionAliquot(AdsorptionAliquot aliquot)
        {
            EnsureCanRecord();
            ArgumentNullException.ThrowIfNull(aliquot);
            var specimen = RequireOpenSpecimen(aliquot.SpecimenId);
            if (!AdsorptionMethod.All.Contains(aliquot.Method, StringComparer.Ordinal))
                throw new ArgumentException("The adsorption method must be auto or allo.");
            var cells = CleanRequired(aliquot.AdsorbingCells, MaxWorkupNameLength, "Adsorbing cells");
            var parsed = AntigenNegativeRequirement.Parse(aliquot.AdsorbingAntigens);
            if (parsed.Unrecognized.Count > 0)
                throw new ArgumentException("Unknown antigen(s) on the adsorbing cells: " + string.Join(", ", parsed.Unrecognized));
            var antigens = parsed.Canonical ?? string.Empty;
            if (aliquot.Adsorptions is < 1 or > 6)
                throw new ArgumentException("The number of adsorptions must be 1–6.");
            if (aliquot.RunId is int runId &&
                !string.Equals(GetPanelRun(runId)?.SpecimenId, specimen.AccessionNumber, StringComparison.Ordinal))
                throw new ArgumentException($"Panel run {runId} is not a run of {specimen.AccessionNumber}.");
            var prepared = CleanDay(aliquot.PreparedOn, "Prepared on", required: false)
                           ?? DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var notes = CleanOptional(aliquot.Notes, MaxWorkupTextLength, "Notes");
            int id;
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    INSERT INTO adsorption_aliquots (specimen_id, method, adsorbing_cells, adsorbing_antigens, adsorptions, run_id,
                        prepared_on, notes, recorded_by, recorded_at)
                    VALUES ($sid, $method, $cells, $antigens, $n, $run, $on, $notes, $by, $at);
                    SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$sid", specimen.AccessionNumber);
                cmd.Parameters.AddWithValue("$method", aliquot.Method);
                cmd.Parameters.AddWithValue("$cells", cells);
                cmd.Parameters.AddWithValue("$antigens", antigens);
                cmd.Parameters.AddWithValue("$n", aliquot.Adsorptions);
                cmd.Parameters.AddWithValue("$run", (object?)aliquot.RunId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$on", prepared);
                cmd.Parameters.AddWithValue("$notes", (object?)notes ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$by", Session.CurrentLogin);
                cmd.Parameters.AddWithValue("$at", NowMinute());
                id = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            AppendAudit("add_adsorption_aliquot", "specimen", specimen.AccessionNumber, null, null,
                JsonSerializer.Serialize(new { id, method = aliquot.Method, cells, antigens, adsorptions = aliquot.Adsorptions, runId = aliquot.RunId, prepared, notes }));
            return id;
        }

        /// <summary>Deletes an adsorbed aliquot record with a reason. Audited (<c>delete_adsorption_aliquot</c>).</summary>
        public void DeleteAdsorptionAliquot(int id, string reason)
        {
            EnsureCanRecord();
            if (string.IsNullOrWhiteSpace(reason))
                throw new ReasonRequiredException("Enter the reason for deleting this aliquot record.", new[] { "aliquot" });
            string specimen, method, cells;
            using (var q = CreateCommand())
            {
                q.CommandText = "SELECT specimen_id, method, adsorbing_cells FROM adsorption_aliquots WHERE id = $id";
                q.Parameters.AddWithValue("$id", id);
                using var r = q.ExecuteReader();
                if (!r.Read()) throw new ArgumentException($"Aliquot {id} not found.");
                specimen = r.GetString(0);
                method = r.GetString(1);
                cells = r.GetString(2);
            }
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = "DELETE FROM adsorption_aliquots WHERE id = $id";
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
            AppendAudit("delete_adsorption_aliquot", "specimen", specimen, reason.Trim(),
                JsonSerializer.Serialize(new { id, method, cells }), null);
        }

        // ── Special product requirements (#14) ────────────────────────────────

        /// <summary>The patient's manually entered special product requirements, oldest first.</summary>
        public List<SpecialProductRequirement> GetSpecialProductRequirements(string? mrn)
        {
            var list = new List<SpecialProductRequirement>();
            if (PatientHistory.NormalizeMrn(mrn) is not string key) return list;
            using var cmd = CreateCommand();
            cmd.CommandText = @"SELECT id, mrn, product, detail, added_by, added_at
                                FROM special_product_requirements WHERE mrn = $mrn ORDER BY id";
            cmd.Parameters.AddWithValue("$mrn", key);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new SpecialProductRequirement
                {
                    Id = r.GetInt32(0),
                    Mrn = r.GetString(1),
                    Product = r.GetString(2),
                    Detail = r.IsDBNull(3) ? null : r.GetString(3),
                    AddedBy = r.GetString(4),
                    AddedAt = r.GetString(5),
                });
            return list;
        }

        /// <summary>
        /// Adds a special product requirement (irradiated, CMV-safe, washed …) for the patient. "Other"
        /// needs a detail. A repeat of an existing product and detail is refused. Audited
        /// (<c>add_special_product</c>); returns the new id.
        /// </summary>
        public int AddSpecialProductRequirement(SpecialProductRequirement requirement)
        {
            EnsureCanRecord();
            ArgumentNullException.ThrowIfNull(requirement);
            var key = RequireMrn(requirement.Mrn);
            if (!SpecialProduct.IsValid(requirement.Product))
                throw new ArgumentException($"Unknown special product '{requirement.Product}'.");
            var detail = CleanOptional(requirement.Detail, MaxWorkupNameLength, "Detail");
            if (requirement.Product == SpecialProduct.Other && detail == null)
                throw new ArgumentException("Describe the requirement when the product is Other.");
            if (GetSpecialProductRequirements(key).Any(e => e.Product == requirement.Product && e.Detail == detail))
                throw new InvalidOperationException($"{SpecialProduct.Label(requirement.Product)} is already required for MRN {key}.");
            int id;
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    INSERT INTO special_product_requirements (mrn, product, detail, added_by, added_at)
                    VALUES ($mrn, $product, $detail, $by, $at);
                    SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$mrn", key);
                cmd.Parameters.AddWithValue("$product", requirement.Product);
                cmd.Parameters.AddWithValue("$detail", (object?)detail ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$by", Session.CurrentLogin);
                cmd.Parameters.AddWithValue("$at", NowMinute());
                id = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            AppendAudit("add_special_product", "patient", key, null, null,
                JsonSerializer.Serialize(new { id, product = requirement.Product, detail }));
            return id;
        }

        /// <summary>Removes a special product requirement with a reason. Audited (<c>remove_special_product</c>).</summary>
        public void RemoveSpecialProductRequirement(int id, string reason)
        {
            EnsureCanRecord();
            if (string.IsNullOrWhiteSpace(reason))
                throw new ReasonRequiredException("Enter the reason for removing this transfusion requirement.", new[] { "requirement" });
            string mrn, product;
            string? detail;
            using (var q = CreateCommand())
            {
                q.CommandText = "SELECT mrn, product, detail FROM special_product_requirements WHERE id = $id";
                q.Parameters.AddWithValue("$id", id);
                using var r = q.ExecuteReader();
                if (!r.Read()) throw new ArgumentException($"Requirement {id} not found.");
                mrn = r.GetString(0);
                product = r.GetString(1);
                detail = r.IsDBNull(2) ? null : r.GetString(2);
            }
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = "DELETE FROM special_product_requirements WHERE id = $id";
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
            AppendAudit("remove_special_product", "patient", mrn, reason.Trim(),
                JsonSerializer.Serialize(new { id, product, detail }), null);
        }

        // ── Critical-result calls (#19) ───────────────────────────────────────

        /// <summary>Critical-result calls recorded on the specimen, oldest first.</summary>
        public List<CriticalResultCall> GetCriticalResultCalls(string specimenId) =>
            QueryCalls("specimen_id = $sid", cmd => cmd.Parameters.AddWithValue("$sid", specimenId));

        /// <summary>Every critical-result call (the Worklist reads these once per refresh).</summary>
        public List<CriticalResultCall> GetAllCriticalResultCalls() => QueryCalls("1 = 1", _ => { });

        private List<CriticalResultCall> QueryCalls(string where, Action<DbCommand> bind)
        {
            var list = new List<CriticalResultCall>();
            using var cmd = CreateCommand();
            cmd.CommandText = $@"SELECT id, specimen_id, antibodies, notified_person, called_at, called_by, read_back, notes, recorded_at
                                 FROM critical_result_calls WHERE {where} ORDER BY called_at, id";
            bind(cmd);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new CriticalResultCall
                {
                    Id = r.GetInt32(0),
                    SpecimenId = r.GetString(1),
                    Antibodies = r.GetString(2),
                    NotifiedPerson = r.GetString(3),
                    CalledAt = r.GetString(4),
                    CalledBy = r.GetString(5),
                    ReadBack = Convert.ToInt64(r.GetValue(6), CultureInfo.InvariantCulture) != 0,
                    Notes = r.IsDBNull(7) ? null : r.GetString(7),
                    RecordedAt = r.GetString(8),
                });
            return list;
        }

        /// <summary>
        /// Records a critical-result call: the antibodies reported, who was notified, when (not in
        /// the future; blank means now) and whether the result was read back. The caller is the
        /// signed-in login. Audited (<c>critical_result_call</c>); returns the new id.
        /// </summary>
        public int AddCriticalResultCall(CriticalResultCall call)
        {
            EnsureCanRecord();
            ArgumentNullException.ThrowIfNull(call);
            var specimen = GetSpecimen(call.SpecimenId) ?? throw new ArgumentException($"Specimen {call.SpecimenId} not found.");
            var antibodies = FinalAntibodyParser.Split(call.Antibodies);
            if (antibodies.Count == 0)
                throw new ArgumentException("Name the antibody or antibodies that were reported.");
            var antibodyText = CleanRequired(string.Join(", ", antibodies), 200, "Antibodies");
            var person = CleanRequired(call.NotifiedPerson, MaxWorkupNameLength, "Person notified");
            var notes = CleanOptional(call.Notes, MaxWorkupTextLength, "Notes");
            var now = DateTime.Now;
            string calledAt;
            if (string.IsNullOrWhiteSpace(call.CalledAt)) calledAt = now.ToString(Minute, CultureInfo.InvariantCulture);
            else
            {
                if (!DateTime.TryParse(call.CalledAt.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
                    throw new ArgumentException($"Call time '{call.CalledAt}' is not a valid date and time.");
                if (at > now.AddMinutes(5)) throw new ArgumentException("The call time cannot be in the future.");
                calledAt = at.ToString(Minute, CultureInfo.InvariantCulture);
            }
            int id;
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    INSERT INTO critical_result_calls (specimen_id, antibodies, notified_person, called_at, called_by, read_back, notes, recorded_at)
                    VALUES ($sid, $abs, $person, $at, $by, $rb, $notes, $rec);
                    SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$sid", specimen.AccessionNumber);
                cmd.Parameters.AddWithValue("$abs", antibodyText);
                cmd.Parameters.AddWithValue("$person", person);
                cmd.Parameters.AddWithValue("$at", calledAt);
                cmd.Parameters.AddWithValue("$by", Session.CurrentLogin);
                cmd.Parameters.AddWithValue("$rb", call.ReadBack ? 1 : 0);
                cmd.Parameters.AddWithValue("$notes", (object?)notes ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$rec", NowMinute());
                id = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            AppendAudit("critical_result_call", "specimen", specimen.AccessionNumber, null, null,
                JsonSerializer.Serialize(new { id, antibodies = antibodyText, notified = person, calledAt, readBack = call.ReadBack, notes }));
            return id;
        }

        // ── Second-technologist grid review (#16) ─────────────────────────────

        /// <summary>Grid reviews of the specimen, oldest first.</summary>
        public List<GridReview> GetGridReviews(string specimenId)
        {
            var list = new List<GridReview>();
            using var cmd = CreateCommand();
            cmd.CommandText = @"SELECT id, specimen_id, reviewed_by, reviewed_at, grid_hash, grid_snapshot, outcome, discrepancies, notes
                                FROM grid_reviews WHERE specimen_id = $sid ORDER BY id";
            cmd.Parameters.AddWithValue("$sid", specimenId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new GridReview
                {
                    Id = r.GetInt32(0),
                    SpecimenId = r.GetString(1),
                    ReviewedBy = r.GetString(2),
                    ReviewedAt = r.GetString(3),
                    GridHash = r.GetString(4),
                    GridSnapshot = r.GetString(5),
                    Outcome = r.GetString(6),
                    Discrepancies = r.GetString(7),
                    Notes = r.IsDBNull(8) ? null : r.GetString(8),
                });
            return list;
        }

        /// <summary>
        /// Records a second-technologist review of the specimen's current reaction grid. The reviewer
        /// is the signed-in login and must differ from every login that entered or changed grades on
        /// the specimen. With discrepancies the outcome is "discrepant" and the grid is not verified;
        /// without, it is "verified" for exactly the grid that was reviewed (its hash). Refused after a
        /// confirmed identification or on a cancelled investigation. Audited (<c>grid_review</c>).
        /// </summary>
        public int RecordGridReview(string specimenId, IReadOnlyList<string> discrepancies, string? notes)
        {
            EnsureCanRecord();
            ArgumentNullException.ThrowIfNull(discrepancies);
            var specimen = RequireOpenSpecimen(specimenId);
            if (specimen.HasFinalCall)
                throw new RecordLockedException(specimen.AccessionNumber);
            var reviewer = Session.CurrentLogin;
            var entered = GridReviewService.GradeEnteredBy(this, specimen.AccessionNumber);
            if (entered.Count == 0)
                throw new InvalidOperationException("No grades have been entered on this specimen yet, so there is nothing to review.");
            if (entered.Contains(reviewer, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"The grid must be reviewed by a different technologist: {reviewer} entered or changed grades on {specimen.AccessionNumber}.");
            var lines = discrepancies.Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim()).ToList();
            var cleanNotes = CleanOptional(notes, MaxWorkupTextLength, "Notes");
            var snapshot = GridReviewService.Snapshot(this, specimen.AccessionNumber);
            var hash = GridReviewService.Hash(snapshot);
            var outcome = lines.Count == 0 ? GridReviewOutcome.Verified : GridReviewOutcome.Discrepant;
            var at = NowMinute();
            int id;
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    INSERT INTO grid_reviews (specimen_id, reviewed_by, reviewed_at, grid_hash, grid_snapshot, outcome, discrepancies, notes)
                    VALUES ($sid, $by, $at, $hash, $snap, $outcome, $disc, $notes);
                    SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$sid", specimen.AccessionNumber);
                cmd.Parameters.AddWithValue("$by", reviewer);
                cmd.Parameters.AddWithValue("$at", at);
                cmd.Parameters.AddWithValue("$hash", hash);
                cmd.Parameters.AddWithValue("$snap", string.Join("\n", snapshot));
                cmd.Parameters.AddWithValue("$outcome", outcome);
                cmd.Parameters.AddWithValue("$disc", string.Join("\n", lines));
                cmd.Parameters.AddWithValue("$notes", (object?)cleanNotes ?? DBNull.Value);
                id = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            AppendAudit("grid_review", "specimen", specimen.AccessionNumber, cleanNotes, null,
                JsonSerializer.Serialize(new { id, outcome, gridHash = hash, grades = snapshot.Count, discrepancies = lines, enteredBy = entered }));
            return id;
        }
    }
}

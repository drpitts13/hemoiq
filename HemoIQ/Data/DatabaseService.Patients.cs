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
    /// <summary>Permanent patient records keyed by MRN.</summary>
    public partial class DatabaseService
    {
        public List<Patient> GetAllPatients()
        {
            // One query, not one per patient (#48: 25,000 patients took over 3 s one by one).
            var list = new List<Patient>();
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM patients ORDER BY mrn";
            using var r = new OrdinalCachingReader(cmd.ExecuteReader());
            while (r.Read()) list.Add(ReadPatient(r));
            return list;
        }

        public Patient? GetPatient(string? mrn)
        {
            var key = Services.PatientHistory.NormalizeMrn(mrn);
            if (key == null) return null;
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM patients WHERE mrn = $mrn";
            cmd.Parameters.AddWithValue("$mrn", key);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            return ReadPatient(r);
        }

        private static Patient ReadPatient(DbDataReader r) =>
            new Patient
            {
                Mrn = r.GetString(r.GetOrdinal("mrn")),
                RowVersion = SafeGetLong(r, "row_version"),
                Name = SafeGetString(r, "name"),
                DateOfBirth = SafeGetString(r, "date_of_birth"),
                BloodBankComments = SafeGetString(r, "blood_bank_comments"),
                TransfusionRequirements = SafeGetString(r, "transfusion_requirements"),
                AntigenNegative = SafeGetString(r, "antigen_negative"),
                HpcTransplant = Services.HpcTransplant.Normalize(SafeGetString(r, "hpc_transplant")),
                HpcTransplantDate = SafeGetString(r, "hpc_transplant_date"),
                Sex = Models.PatientSex.Normalize(SafeGetString(r, "sex")),
                UpdatedAt = SafeGetString(r, "updated_at"),
            };

        /// <summary>
        /// Creates or updates the permanent patient record for an MRN.
        /// Audited with before and after values; not locked by a specimen's
        /// final call because it spans the patient's specimens.
        /// </summary>
        public void SavePatient(Patient patient)
        {
            ArgumentNullException.ThrowIfNull(patient);
            EnsureCanRecord();
            RunInTransaction(() => SavePatientCore(patient));
        }

        private void SavePatientCore(Patient patient)
        {
            var key = Services.PatientHistory.NormalizeMrn(patient.Mrn)
                      ?? throw new ArgumentException("MRN is required for a patient record.");
            if (key.Length > 64) throw new ArgumentException("MRN cannot be longer than 64 characters.");
            string? dob = null;
            if (!string.IsNullOrWhiteSpace(patient.DateOfBirth))
            {
                if (!DateTime.TryParse(patient.DateOfBirth.Trim(), System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var d))
                    throw new ArgumentException($"Date of birth '{patient.DateOfBirth}' is not a valid date.");
                if (d.Date > DateTime.Today) throw new ArgumentException("Date of birth cannot be in the future.");
                dob = d.ToString("yyyy-MM-dd");
            }
            static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
            var antigenNegative = Services.AntigenNegativeRequirement.Parse(patient.AntigenNegative);
            if (antigenNegative.Unrecognized.Count > 0)
                throw new ArgumentException(
                    $"Antigen-negative requirement: {string.Join(", ", antigenNegative.Unrecognized)} is not a recognized antigen. " +
                    "Enter antigen codes such as E, K, Fya; write other requirements under Transfusion requirements.");
            var transplant = Services.HpcTransplant.Normalize(patient.HpcTransplant);
            string? transplantDate = null;
            if (transplant != Services.HpcTransplant.None && !string.IsNullOrWhiteSpace(patient.HpcTransplantDate))
            {
                if (!DateTime.TryParse(patient.HpcTransplantDate.Trim(), System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var t))
                    throw new ArgumentException($"Transplant date '{patient.HpcTransplantDate}' is not a valid date.");
                if (t.Date > DateTime.Today) throw new ArgumentException("Transplant date cannot be in the future.");
                transplantDate = t.ToString("yyyy-MM-dd");
            }
            var after = new Patient
            {
                Mrn = key,
                HpcTransplant = transplant,
                HpcTransplantDate = transplantDate,
                Name = Clean(patient.Name),
                DateOfBirth = dob,
                Sex = Models.PatientSex.Normalize(patient.Sex),
                BloodBankComments = Clean(patient.BloodBankComments),
                TransfusionRequirements = Clean(patient.TransfusionRequirements),
                AntigenNegative = antigenNegative.Canonical,
            };
            // A record edited from a screen carries the version it was read at (#22): refuse to
            // overwrite a change another workstation made meanwhile.
            EnsureRowVersion("patients", "mrn", key, patient.RowVersion, $"Patient {key}");
            var before = GetPatient(key);
            if (before != null && before.Name == after.Name && before.DateOfBirth == after.DateOfBirth &&
                before.BloodBankComments == after.BloodBankComments &&
                before.TransfusionRequirements == after.TransfusionRequirements &&
                before.AntigenNegative == after.AntigenNegative &&
                before.HpcTransplant == after.HpcTransplant && before.HpcTransplantDate == after.HpcTransplantDate &&
                before.Sex == after.Sex)
                return;

            using var cmd = CreateCommand();
            cmd.CommandText = Sql(@"
                INSERT INTO patients (mrn, name, date_of_birth, blood_bank_comments, transfusion_requirements, antigen_negative,
                                      hpc_transplant, hpc_transplant_date, sex, updated_at)
                VALUES ($mrn, $name, $dob, $comments, $req, $neg, $hpc, $hpcdate, $sex, $at)
                ON CONFLICT(mrn) DO UPDATE SET name = $name, date_of_birth = $dob,
                    blood_bank_comments = $comments, transfusion_requirements = $req, antigen_negative = $neg,
                    hpc_transplant = $hpc, hpc_transplant_date = $hpcdate, sex = $sex, updated_at = $at", @"
                UPDATE patients WITH (UPDLOCK, SERIALIZABLE) SET name = $name, date_of_birth = $dob,
                    blood_bank_comments = $comments, transfusion_requirements = $req, antigen_negative = $neg,
                    hpc_transplant = $hpc, hpc_transplant_date = $hpcdate, sex = $sex, updated_at = $at
                WHERE mrn = $mrn;
                IF @@ROWCOUNT = 0
                    INSERT INTO patients (mrn, name, date_of_birth, blood_bank_comments, transfusion_requirements, antigen_negative,
                                          hpc_transplant, hpc_transplant_date, sex, updated_at)
                    VALUES ($mrn, $name, $dob, $comments, $req, $neg, $hpc, $hpcdate, $sex, $at);");
            cmd.Parameters.AddWithValue("$mrn", key);
            cmd.Parameters.AddWithValue("$name", (object?)after.Name ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$dob", (object?)after.DateOfBirth ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$comments", (object?)after.BloodBankComments ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$req", (object?)after.TransfusionRequirements ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$neg", (object?)after.AntigenNegative ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$hpc", after.HpcTransplant);
            cmd.Parameters.AddWithValue("$hpcdate", (object?)after.HpcTransplantDate ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$sex", after.Sex);
            cmd.Parameters.AddWithValue("$at", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            cmd.ExecuteNonQuery();
            object? Snap(Patient? p) => p == null ? null : new
            {
                name = p.Name, dateOfBirth = p.DateOfBirth, sex = p.Sex,
                bloodBankComments = p.BloodBankComments, transfusionRequirements = p.TransfusionRequirements,
                antigenNegative = p.AntigenNegative,
                hpcTransplant = p.HpcTransplant, hpcTransplantDate = p.HpcTransplantDate,
            };
            AppendAudit(before == null ? "add_patient" : "update_patient", "patient", key, null,
                before == null ? null : JsonSerializer.Serialize(Snap(before)),
                JsonSerializer.Serialize(Snap(after)));
        }
        /// <summary>The patient's structured molecular genotype, one entry per gene, in gene order.</summary>
        public List<PatientGenotypeEntry> GetPatientGenotype(string? mrn)
        {
            var list = new List<PatientGenotypeEntry>();
            var key = Services.PatientHistory.NormalizeMrn(mrn);
            if (key == null) return list;
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM patient_genotype WHERE mrn = $mrn ORDER BY gene";
            cmd.Parameters.AddWithValue("$mrn", key);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new PatientGenotypeEntry
                {
                    Mrn = r.GetString(r.GetOrdinal("mrn")),
                    Gene = r.GetString(r.GetOrdinal("gene")),
                    Allele1 = r.GetString(r.GetOrdinal("allele1")),
                    Allele2 = SafeGetString(r, "allele2") ?? "",
                    Predicted = SafeGetString(r, "predicted") ?? "",
                    ReportedPhenotype = SafeGetString(r, "reported_phenotype") ?? "",
                    SampleId = SafeGetString(r, "sample_id") ?? "",
                    SourceFile = SafeGetString(r, "source_file") ?? "",
                    ImportedAt = SafeGetString(r, "imported_at") ?? "",
                    ImportedBy = SafeGetString(r, "imported_by") ?? "",
                });
            }
            return list;
        }

        /// <summary>
        /// Stores the genes of one confirmed molecular genotyping report for a patient in one transaction,
        /// replacing earlier entries for the same genes (genes not in the report are kept). The patient must
        /// already have a record or a specimen with this MRN. Every gene must be in the ISBT allele catalog.
        /// Requires RecordResults; one audit entry with the before and after genes.
        /// </summary>
        public void SavePatientGenotype(string mrn, string sampleId, string sourceFile, IReadOnlyList<PatientGenotypeEntry> entries)
        {
            EnsureCanRecord();
            var key = Services.PatientHistory.NormalizeMrn(mrn)
                      ?? throw new ArgumentException("MRN is required to store a genotype.");
            if (entries.Count == 0) throw new ArgumentException("The report has no genes to store.");
            if (GetPatient(key) == null && !GetSpecimensByMrn(key).Any())
                throw new ArgumentException($"No patient or specimen has MRN {key}. Create the patient record first.");
            var catalog = Services.IsbtAlleleCatalog.Default;
            var genes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in entries)
            {
                if (catalog.Gene(e.Gene) == null)
                    throw new ArgumentException($"Gene {e.Gene} is not in the ISBT allele catalog.");
                if (!genes.Add(e.Gene.Trim().ToUpperInvariant()))
                    throw new ArgumentException($"Gene {e.Gene} is listed twice in the report.");
                if (string.IsNullOrWhiteSpace(e.Allele1) || e.Allele1.Trim().Length > 40 || (e.Allele2 ?? "").Trim().Length > 40)
                    throw new ArgumentException($"Gene {e.Gene}: each allele must be 1 to 40 characters.");
            }
            var before = GetPatientGenotype(key).Where(g => genes.Contains(g.Gene)).ToList();
            var now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            var by = Session.CurrentLogin;
            static object Snap(IEnumerable<PatientGenotypeEntry> list) =>
                list.Select(g => new { gene = g.Gene, allele1 = g.Allele1, allele2 = g.Allele2, predicted = g.Predicted }).ToList();
            var after = entries.Select(e => new PatientGenotypeEntry
            {
                Mrn = key,
                Gene = e.Gene.Trim().ToUpperInvariant(),
                Allele1 = e.Allele1.Trim(),
                Allele2 = (e.Allele2 ?? "").Trim(),
                Predicted = e.Predicted ?? "",
                ReportedPhenotype = e.ReportedPhenotype ?? "",
            }).OrderBy(e => e.Gene, StringComparer.Ordinal).ToList();
            RunInTransaction(() =>
            {
                foreach (var e in after)
                {
                    using var cmd = CreateCommand();
                    cmd.CommandText = Sql(@"
                        INSERT INTO patient_genotype (mrn, gene, allele1, allele2, predicted, reported_phenotype,
                                                      sample_id, source_file, imported_at, imported_by)
                        VALUES ($mrn, $gene, $a1, $a2, $pred, $rep, $sample, $file, $at, $by)
                        ON CONFLICT(mrn, gene) DO UPDATE SET allele1 = $a1, allele2 = $a2, predicted = $pred,
                            reported_phenotype = $rep, sample_id = $sample, source_file = $file,
                            imported_at = $at, imported_by = $by", @"
                        UPDATE patient_genotype WITH (UPDLOCK, SERIALIZABLE) SET allele1 = $a1, allele2 = $a2, predicted = $pred,
                            reported_phenotype = $rep, sample_id = $sample, source_file = $file,
                            imported_at = $at, imported_by = $by
                        WHERE mrn = $mrn AND gene = $gene;
                        IF @@ROWCOUNT = 0
                            INSERT INTO patient_genotype (mrn, gene, allele1, allele2, predicted, reported_phenotype,
                                                          sample_id, source_file, imported_at, imported_by)
                            VALUES ($mrn, $gene, $a1, $a2, $pred, $rep, $sample, $file, $at, $by);");
                    cmd.Parameters.AddWithValue("$mrn", key);
                    cmd.Parameters.AddWithValue("$gene", e.Gene);
                    cmd.Parameters.AddWithValue("$a1", e.Allele1);
                    cmd.Parameters.AddWithValue("$a2", e.Allele2);
                    cmd.Parameters.AddWithValue("$pred", e.Predicted);
                    cmd.Parameters.AddWithValue("$rep", e.ReportedPhenotype);
                    cmd.Parameters.AddWithValue("$sample", sampleId.Trim());
                    cmd.Parameters.AddWithValue("$file", Path.GetFileName(sourceFile));
                    cmd.Parameters.AddWithValue("$at", now);
                    cmd.Parameters.AddWithValue("$by", by);
                    cmd.ExecuteNonQuery();
                }
                AppendAudit("import_genotype", "patient", key,
                    $"Molecular genotyping report {Path.GetFileName(sourceFile)}, sample {sampleId.Trim()}",
                    before.Count == 0 ? null : JsonSerializer.Serialize(Snap(before)),
                    JsonSerializer.Serialize(Snap(after)));
            });
        }
    }
}

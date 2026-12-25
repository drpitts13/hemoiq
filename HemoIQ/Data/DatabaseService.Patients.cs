using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>Permanent patient records keyed by MRN.</summary>
    public partial class DatabaseService
    {
        public List<Patient> GetAllPatients()
        {
            var list = new List<Patient>();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT mrn FROM patients ORDER BY mrn";
            var mrns = new List<string>();
            using (var r = cmd.ExecuteReader())
                while (r.Read()) mrns.Add(r.GetString(0));
            foreach (var m in mrns)
                if (GetPatient(m) is Patient p) list.Add(p);
            return list;
        }

        public Patient? GetPatient(string? mrn)
        {
            var key = Services.PatientHistory.NormalizeMrn(mrn);
            if (key == null) return null;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM patients WHERE mrn = $mrn";
            cmd.Parameters.AddWithValue("$mrn", key);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            return new Patient
            {
                Mrn = r.GetString(r.GetOrdinal("mrn")),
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
        }

        /// <summary>
        /// Creates or updates the permanent patient record for an MRN.
        /// Audited with before and after values; not locked by a specimen's
        /// final call because it spans the patient's specimens.
        /// </summary>
        public void SavePatient(Patient patient)
        {
            EnsureCanRecord();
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
            var before = GetPatient(key);
            if (before != null && before.Name == after.Name && before.DateOfBirth == after.DateOfBirth &&
                before.BloodBankComments == after.BloodBankComments &&
                before.TransfusionRequirements == after.TransfusionRequirements &&
                before.AntigenNegative == after.AntigenNegative &&
                before.HpcTransplant == after.HpcTransplant && before.HpcTransplantDate == after.HpcTransplantDate &&
                before.Sex == after.Sex)
                return;

            using var cmd = _conn.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO patients (mrn, name, date_of_birth, blood_bank_comments, transfusion_requirements, antigen_negative,
                                      hpc_transplant, hpc_transplant_date, sex, updated_at)
                VALUES ($mrn, $name, $dob, $comments, $req, $neg, $hpc, $hpcdate, $sex, $at)
                ON CONFLICT(mrn) DO UPDATE SET name = $name, date_of_birth = $dob,
                    blood_bank_comments = $comments, transfusion_requirements = $req, antigen_negative = $neg,
                    hpc_transplant = $hpc, hpc_transplant_date = $hpcdate, sex = $sex, updated_at = $at";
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
    }
}

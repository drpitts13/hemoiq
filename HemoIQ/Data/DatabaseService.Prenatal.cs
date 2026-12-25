using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Data.Providers;

namespace HemoIQ.Data
{
    /// <summary>
    /// Prenatal (HDFN) details recorded on a specimen (<c>prenatal_records</c>): gestational age or
    /// EDD, RhIG, and the father of baby's antigen typing. Audited with before and after values.
    /// </summary>
    public partial class DatabaseService
    {
        /// <summary>Migration: the prenatal_records table.</summary>
        private void MigratePrenatalRecords()
        {
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS prenatal_records (
                    specimen_id TEXT PRIMARY KEY,
                    gestational_weeks INTEGER CHECK (gestational_weeks IS NULL OR gestational_weeks BETWEEN 0 AND 44),
                    gestational_days INTEGER CHECK (gestational_days IS NULL OR gestational_days BETWEEN 0 AND 6),
                    estimated_delivery_date TEXT,
                    rhig_given TEXT NOT NULL DEFAULT 'unknown' CHECK (rhig_given IN ('unknown', 'no', 'yes')),
                    rhig_date TEXT,
                    partner_antigens TEXT,
                    notes TEXT,
                    updated_by TEXT,
                    updated_at TEXT,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");
        }

        public PrenatalRecord? GetPrenatalRecord(string specimenId)
        {
            using var cmd = CreateCommand();
            cmd.CommandText = "SELECT * FROM prenatal_records WHERE specimen_id = $sid";
            cmd.Parameters.AddWithValue("$sid", specimenId);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            return new PrenatalRecord
            {
                SpecimenId = r.GetString(r.GetOrdinal("specimen_id")),
                GestationalWeeks = int.TryParse(SafeGetString(r, "gestational_weeks"), out var w) ? w : null,
                GestationalDays = int.TryParse(SafeGetString(r, "gestational_days"), out var d) ? d : null,
                EstimatedDeliveryDate = SafeGetString(r, "estimated_delivery_date"),
                RhigGiven = Models.RhigGiven.Normalize(SafeGetString(r, "rhig_given")),
                RhigDate = SafeGetString(r, "rhig_date"),
                PartnerAntigens = PrenatalAssessment.DeserializePartner(SafeGetString(r, "partner_antigens")),
                Notes = SafeGetString(r, "notes"),
                UpdatedBy = SafeGetString(r, "updated_by"),
                UpdatedAt = SafeGetString(r, "updated_at"),
            };
        }

        /// <summary>
        /// Creates or updates the prenatal record of a specimen. Validated by
        /// <see cref="PrenatalAssessment.Validate"/> (gestational age 0–44 weeks + 0–6 days, dates,
        /// known partner antigens). A save that changes nothing writes nothing. Refused on a
        /// cancelled investigation. Audited (<c>add_prenatal</c> / <c>update_prenatal</c>).
        /// </summary>
        public void SavePrenatalRecord(PrenatalRecord record)
        {
            EnsureCanRecord();
            ArgumentNullException.ThrowIfNull(record);
            var specimen = GetSpecimen(record.SpecimenId)
                           ?? throw new ArgumentException($"Specimen {record.SpecimenId} not found.");
            if (specimen.IsCancelled)
                throw new RecordLockedException(specimen.AccessionNumber, cancelled: true);
            var clean = PrenatalAssessment.Validate(record, DateTime.Today);
            var before = GetPrenatalRecord(specimen.AccessionNumber);
            var beforeJson = before == null ? null : PrenatalAssessment.Snapshot(before);
            var afterJson = PrenatalAssessment.Snapshot(clean);
            if (beforeJson == afterJson) return;

            using (var cmd = CreateCommand())
            {
                cmd.CommandText = Sql(@"
                    INSERT INTO prenatal_records (specimen_id, gestational_weeks, gestational_days, estimated_delivery_date,
                        rhig_given, rhig_date, partner_antigens, notes, updated_by, updated_at)
                    VALUES ($sid, $w, $d, $edd, $rg, $rd, $partner, $notes, $by, $at)
                    ON CONFLICT(specimen_id) DO UPDATE SET gestational_weeks = $w, gestational_days = $d,
                        estimated_delivery_date = $edd, rhig_given = $rg, rhig_date = $rd, partner_antigens = $partner,
                        notes = $notes, updated_by = $by, updated_at = $at", @"
                    UPDATE prenatal_records WITH (UPDLOCK, SERIALIZABLE) SET gestational_weeks = $w, gestational_days = $d,
                        estimated_delivery_date = $edd, rhig_given = $rg, rhig_date = $rd, partner_antigens = $partner,
                        notes = $notes, updated_by = $by, updated_at = $at
                    WHERE specimen_id = $sid;
                    IF @@ROWCOUNT = 0
                        INSERT INTO prenatal_records (specimen_id, gestational_weeks, gestational_days, estimated_delivery_date,
                            rhig_given, rhig_date, partner_antigens, notes, updated_by, updated_at)
                        VALUES ($sid, $w, $d, $edd, $rg, $rd, $partner, $notes, $by, $at);");
                cmd.Parameters.AddWithValue("$sid", specimen.AccessionNumber);
                cmd.Parameters.AddWithValue("$w", (object?)clean.GestationalWeeks ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$d", (object?)clean.GestationalDays ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$edd", (object?)clean.EstimatedDeliveryDate ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$rg", clean.RhigGiven);
                cmd.Parameters.AddWithValue("$rd", (object?)clean.RhigDate ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$partner", PrenatalAssessment.SerializePartner(clean.PartnerAntigens));
                cmd.Parameters.AddWithValue("$notes", (object?)clean.Notes ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$by", Session.CurrentLogin);
                cmd.Parameters.AddWithValue("$at", DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
                cmd.ExecuteNonQuery();
            }
            AppendAudit(before == null ? "add_prenatal" : "update_prenatal", "specimen", specimen.AccessionNumber, null,
                beforeJson, afterJson);
        }
    }
}

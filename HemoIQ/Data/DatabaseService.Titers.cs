using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using HemoIQ.Data.Providers;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data
{
    /// <summary>
    /// Antibody titers recorded on specimens (<c>specimen_titers</c>). A titration is usually done
    /// after the identification is confirmed, so recording a titer is not blocked by the record
    /// lock; every add and delete is audited instead.
    /// </summary>
    public partial class DatabaseService
    {
        /// <summary>Migration: the specimen_titers table.</summary>
        private void MigrateTiterResults()
        {
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS specimen_titers (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    specimen_id TEXT NOT NULL,
                    antibody TEXT NOT NULL CHECK (length(antibody) BETWEEN 6 AND 40),
                    method TEXT NOT NULL CHECK (length(method) BETWEEN 1 AND 40),
                    titer INTEGER NOT NULL CHECK (titer BETWEEN 1 AND 4096),
                    score INTEGER CHECK (score IS NULL OR score BETWEEN 0 AND 300),
                    tested_on TEXT NOT NULL,
                    notes TEXT,
                    recorded_by TEXT NOT NULL,
                    recorded_at TEXT NOT NULL,
                    FOREIGN KEY (specimen_id) REFERENCES specimens(accession_number) ON DELETE CASCADE
                )");
            ExecNonQuery("CREATE INDEX IF NOT EXISTS ix_specimen_titers_specimen ON specimen_titers(specimen_id)");
        }

        /// <summary>Titers recorded on one specimen, oldest first.</summary>
        public List<TiterResult> GetTiterResults(string specimenId) =>
            QueryTiters("t.specimen_id = $sid", cmd => cmd.Parameters.AddWithValue("$sid", specimenId));

        /// <summary>Titers recorded on every specimen with this MRN, oldest first.</summary>
        public List<TiterResult> GetTiterResultsByMrn(string mrn)
        {
            var key = PatientHistory.NormalizeMrn(mrn);
            if (key == null) return new List<TiterResult>();
            return QueryTiters("t.specimen_id IN (SELECT accession_number FROM specimens WHERE mrn = $mrn)",
                cmd => cmd.Parameters.AddWithValue("$mrn", key));
        }

        /// <summary>Every recorded titer, oldest first (the Worklist reads these once per refresh).</summary>
        public List<TiterResult> GetAllTiterResults() => QueryTiters("1 = 1", _ => { });

        private List<TiterResult> QueryTiters(string where, Action<DbCommand> bind)
        {
            var list = new List<TiterResult>();
            using var cmd = CreateCommand();
            cmd.CommandText = $@"
                SELECT t.id, t.specimen_id, t.antibody, t.method, t.titer, t.score, t.tested_on, t.notes,
                       t.recorded_by, t.recorded_at
                FROM specimen_titers t WHERE {where} ORDER BY t.tested_on, t.id";
            bind(cmd);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new TiterResult
                {
                    Id = r.GetInt32(0),
                    SpecimenId = r.GetString(1),
                    Antibody = r.GetString(2),
                    Method = r.GetString(3),
                    Titer = r.GetInt32(4),
                    Score = r.IsDBNull(5) ? null : r.GetInt32(5),
                    TestedOn = r.GetString(6),
                    Notes = r.IsDBNull(7) ? null : r.GetString(7),
                    RecordedBy = r.GetString(8),
                    RecordedAt = r.GetString(9),
                });
            return list;
        }

        /// <summary>
        /// Records a titer. The antibody must name a known antigen, the titer must be a two-fold
        /// dilution (1, 2, 4 … 4096), the score 0–300, the method 1–40 characters, and the test date
        /// may not be in the future (blank means today). Refused on a cancelled investigation.
        /// Audited (<c>add_titer</c>); returns the new id.
        /// </summary>
        public int AddTiterResult(TiterResult titer)
        {
            EnsureCanRecord();
            ArgumentNullException.ThrowIfNull(titer);
            var specimen = GetSpecimen(titer.SpecimenId)
                           ?? throw new ArgumentException($"Specimen {titer.SpecimenId} not found.");
            if (specimen.IsCancelled)
                throw new RecordLockedException(specimen.AccessionNumber, cancelled: true);
            var clean = TiterHistory.Validate(titer, DateTime.Today);
            var recordedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            int id;
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    INSERT INTO specimen_titers (specimen_id, antibody, method, titer, score, tested_on, notes, recorded_by, recorded_at)
                    VALUES ($sid, $ab, $method, $titer, $score, $on, $notes, $by, $at);
                    SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$sid", specimen.AccessionNumber);
                cmd.Parameters.AddWithValue("$ab", clean.Antibody);
                cmd.Parameters.AddWithValue("$method", clean.Method);
                cmd.Parameters.AddWithValue("$titer", clean.Titer);
                cmd.Parameters.AddWithValue("$score", (object?)clean.Score ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$on", clean.TestedOn);
                cmd.Parameters.AddWithValue("$notes", (object?)clean.Notes ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$by", Session.CurrentLogin);
                cmd.Parameters.AddWithValue("$at", recordedAt);
                id = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            AppendAudit("add_titer", "specimen", specimen.AccessionNumber, null, null,
                JsonSerializer.Serialize(new
                {
                    id, antibody = clean.Antibody, method = clean.Method, titer = clean.Titer,
                    score = clean.Score, testedOn = clean.TestedOn, notes = clean.Notes,
                }));
            return id;
        }

        /// <summary>Deletes a recorded titer with a reason (for example entered on the wrong specimen). Audited (<c>delete_titer</c>).</summary>
        public void DeleteTiterResult(int id, string reason)
        {
            EnsureCanRecord();
            if (string.IsNullOrWhiteSpace(reason))
                throw new ReasonRequiredException("Enter the reason for deleting this titer.", new[] { "titer" });
            var before = QueryTiters("t.id = $id", cmd => cmd.Parameters.AddWithValue("$id", id)).FirstOrDefault()
                         ?? throw new ArgumentException($"Titer {id} not found.");
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = "DELETE FROM specimen_titers WHERE id = $id";
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
            AppendAudit("delete_titer", "specimen", before.SpecimenId, reason.Trim(),
                JsonSerializer.Serialize(new
                {
                    id, antibody = before.Antibody, method = before.Method, titer = before.Titer,
                    score = before.Score, testedOn = before.TestedOn,
                }), null);
        }
    }
}

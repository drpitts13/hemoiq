using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Data.Providers;

namespace HemoIQ.Data
{
    /// <summary>
    /// Competency results from training mode (<c>competency_records</c>), and the marker that tells a
    /// training database from the real one. A competency record holds only the trainee, the date,
    /// the case ids and the scores; it is written to the real database and refused by a training one.
    /// </summary>
    public partial class DatabaseService
    {
        /// <summary>Migration: the competency_records table.</summary>
        private void MigrateCompetencyRecords()
        {
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS competency_records (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    trainee_login TEXT NOT NULL CHECK (length(trainee_login) BETWEEN 1 AND 128),
                    completed_at TEXT NOT NULL,
                    cases TEXT NOT NULL,
                    case_count INTEGER NOT NULL CHECK (case_count >= 1),
                    correct_count INTEGER NOT NULL CHECK (correct_count >= 0),
                    partial_count INTEGER NOT NULL CHECK (partial_count >= 0),
                    missed_count INTEGER NOT NULL CHECK (missed_count >= 0),
                    score_percent INTEGER NOT NULL CHECK (score_percent BETWEEN 0 AND 100),
                    detail TEXT NOT NULL,
                    recorded_by TEXT NOT NULL
                )");
        }

        /// <summary>True when this file is a training workspace (<see cref="TrainingWorkspace"/>), never patient data.</summary>
        /// <remarks>Training workspaces are always SQLite files, so a SQL Server database never is one.</remarks>
        public bool IsTrainingDatabase => !IsSqlServer && PragmaLong("application_id") == TrainingWorkspace.ApplicationId;

        /// <summary>Marks this database as a training workspace. Only <see cref="TrainingWorkspace"/> calls it, on a new file.</summary>
        public void MarkAsTrainingDatabase()
        {
            if (IsSqlServer || !TrainingWorkspace.IsTrainingPath(DbPath))
                throw new InvalidOperationException("Only a database in the training folder can be marked as a training database.");
            ExecNonQuery($"PRAGMA application_id = {TrainingWorkspace.ApplicationId.ToString(CultureInfo.InvariantCulture)}");
        }

        /// <summary>
        /// Records a finished competency session. Refused on a training database (results belong
        /// in the real database) and when the counts do not add up. Audited (<c>add_competency</c>).
        /// </summary>
        public int AddCompetencyRecord(CompetencyRecord record)
        {
            EnsureCanRecord();
            ArgumentNullException.ThrowIfNull(record);
            if (IsTrainingDatabase || !IsSqlServer && TrainingWorkspace.IsTrainingPath(DbPath))
                throw new InvalidOperationException("Competency results are recorded in the laboratory database, not in the training workspace.");
            var login = (record.TraineeLogin ?? string.Empty).Trim();
            if (login.Length == 0 || login.Length > 128) throw new ArgumentException("The trainee login is required.");
            if (record.CaseCount < 1) throw new ArgumentException("A competency session needs at least one case.");
            if (record.CorrectCount < 0 || record.PartialCount < 0 || record.MissedCount < 0 ||
                record.CorrectCount + record.PartialCount + record.MissedCount != record.CaseCount)
                throw new ArgumentException("Correct, partial and missed cases must add up to the number of cases.");
            if (record.ScorePercent < 0 || record.ScorePercent > 100) throw new ArgumentException("The score must be 0–100%.");
            var completed = string.IsNullOrWhiteSpace(record.CompletedAt)
                ? DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                : record.CompletedAt.Trim();
            int id;
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    INSERT INTO competency_records (trainee_login, completed_at, cases, case_count, correct_count, partial_count,
                        missed_count, score_percent, detail, recorded_by)
                    VALUES ($login, $at, $cases, $n, $ok, $partial, $missed, $pct, $detail, $by);
                    SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$login", login);
                cmd.Parameters.AddWithValue("$at", completed);
                cmd.Parameters.AddWithValue("$cases", record.Cases ?? string.Empty);
                cmd.Parameters.AddWithValue("$n", record.CaseCount);
                cmd.Parameters.AddWithValue("$ok", record.CorrectCount);
                cmd.Parameters.AddWithValue("$partial", record.PartialCount);
                cmd.Parameters.AddWithValue("$missed", record.MissedCount);
                cmd.Parameters.AddWithValue("$pct", record.ScorePercent);
                cmd.Parameters.AddWithValue("$detail", record.Detail ?? string.Empty);
                cmd.Parameters.AddWithValue("$by", Session.CurrentLogin);
                id = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            AppendAudit("add_competency", "competency", id.ToString(CultureInfo.InvariantCulture), null, null,
                JsonSerializer.Serialize(new
                {
                    trainee = login, completedAt = completed, cases = record.Cases, caseCount = record.CaseCount,
                    correct = record.CorrectCount, partial = record.PartialCount, missed = record.MissedCount,
                    scorePercent = record.ScorePercent,
                }));
            return id;
        }

        /// <summary>Every competency record, newest first.</summary>
        public List<CompetencyRecord> GetCompetencyRecords()
        {
            var list = new List<CompetencyRecord>();
            using var cmd = CreateCommand();
            cmd.CommandText = @"SELECT id, trainee_login, completed_at, cases, case_count, correct_count, partial_count,
                missed_count, score_percent, detail, recorded_by FROM competency_records ORDER BY completed_at DESC, id DESC";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new CompetencyRecord
                {
                    Id = r.GetInt32(0),
                    TraineeLogin = r.GetString(1),
                    CompletedAt = r.GetString(2),
                    Cases = r.GetString(3),
                    CaseCount = r.GetInt32(4),
                    CorrectCount = r.GetInt32(5),
                    PartialCount = r.GetInt32(6),
                    MissedCount = r.GetInt32(7),
                    ScorePercent = r.GetInt32(8),
                    Detail = r.GetString(9),
                    RecordedBy = r.GetString(10),
                });
            return list;
        }
    }
}

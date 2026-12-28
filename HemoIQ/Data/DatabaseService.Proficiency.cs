using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Data.Providers;

namespace HemoIQ.Data
{
    /// <summary>
    /// Proficiency-testing survey cases (#50), in their own table: never clinical specimens, so they are
    /// never on the Worklist, in analytics or reports, and never sent to the LIS. Recorded only in the
    /// laboratory database (refused in a training workspace). Each write demands RecordResults and is audited.
    /// A case moves one way: testing (panel and grades may be edited) → answer recorded (the answer reported
    /// to the provider; panel, grades and answer are then fixed) → graded (the provider's answer and grade).
    /// </summary>
    public partial class DatabaseService
    {
        public const int MaxProficiencyKeyLength = 40;
        public const int MaxProficiencyTextLength = 500;

        internal const string ProficiencyMigrationDescription =
            "Proficiency-testing survey cases (proficiency_surveys), apart from clinical specimens";

        private void MigrateProficiencySurveys()
        {
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS proficiency_surveys (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    program TEXT NOT NULL CHECK (length(program) BETWEEN 1 AND 40),
                    survey_id TEXT NOT NULL CHECK (length(survey_id) BETWEEN 1 AND 40),
                    specimen_id TEXT NOT NULL CHECK (length(specimen_id) BETWEEN 1 AND 40),
                    received_date TEXT,
                    technologist TEXT NOT NULL CHECK (length(technologist) BETWEEN 1 AND 128),
                    panel_json TEXT NOT NULL,
                    grades_json TEXT NOT NULL,
                    lab_answer TEXT,
                    lab_comment TEXT,
                    answered_by TEXT,
                    answered_at TEXT,
                    graded_answer TEXT,
                    provider_grade TEXT CHECK (provider_grade IS NULL OR provider_grade IN ('acceptable', 'unacceptable', 'not_graded')),
                    graded_by TEXT,
                    graded_at TEXT,
                    created_by TEXT NOT NULL,
                    created_at TEXT NOT NULL,
                    UNIQUE (program, survey_id, specimen_id)
                )");
        }

        private void EnsureNotTrainingForProficiency()
        {
            if (IsTrainingDatabase || !IsSqlServer && TrainingWorkspace.IsTrainingPath(DbPath))
                throw new InvalidOperationException("Proficiency surveys are recorded in the laboratory database, not in the training workspace.");
        }

        private static string ProficiencyKey(string? value, string what)
        {
            var v = (value ?? string.Empty).Trim();
            if (v.Length == 0 || v.Length > MaxProficiencyKeyLength)
                throw new ArgumentException($"The {what} is required (1–{MaxProficiencyKeyLength} characters).");
            return v;
        }

        private static string? ProficiencyText(string? value, string what)
        {
            var v = (value ?? string.Empty).Trim();
            if (v.Length > MaxProficiencyTextLength) throw new ArgumentException($"The {what} is longer than {MaxProficiencyTextLength} characters.");
            return v.Length == 0 ? null : v;
        }

        private static string ProficiencyNow() => DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        /// <summary>Checks the panel snapshot and grades of a case; throws ArgumentException with every problem.</summary>
        private static (string Panel, string Grades) ValidatedPanelAndGrades(ProficiencySurveyCase survey)
        {
            ProficiencyPanel panel;
            List<ProficiencyGradeRow> grades;
            try
            {
                panel = ProficiencyTesting.ParsePanel(survey.PanelJson);
                grades = ProficiencyTesting.ParseGrades(survey.GradesJson);
            }
            catch (JsonException ex)
            {
                throw new ArgumentException("The panel or grades of the survey case are not valid: " + ex.Message, ex);
            }
            if (panel.Cells.Count == 0) throw new ArgumentException("Choose the panel the survey specimen was tested with.");
            var problems = ProficiencyTesting.ValidateGrades(panel, grades);
            if (problems.Count > 0) throw new ArgumentException(string.Join(" ", problems));
            return (ProficiencyTesting.ToJson(panel), ProficiencyTesting.ToJson(ProficiencyTesting.NormalizeGrades(grades)));
        }

        /// <summary>Adds a survey case (testing). Audited (<c>add_proficiency_case</c>).</summary>
        public int AddProficiencyCase(ProficiencySurveyCase survey)
        {
            EnsureCanRecord();
            ArgumentNullException.ThrowIfNull(survey);
            EnsureNotTrainingForProficiency();
            var program = ProficiencyKey(survey.Program, "program");
            var surveyId = ProficiencyKey(survey.SurveyId, "survey");
            var specimen = ProficiencyKey(survey.SpecimenId, "survey specimen");
            var tech = (survey.Technologist ?? string.Empty).Trim();
            if (tech.Length == 0) tech = Session.CurrentLogin;
            if (tech.Length > 128) throw new ArgumentException("The technologist login is too long.");
            var received = ProficiencyText(survey.ReceivedDate, "received date");
            if (received != null && !DateTime.TryParseExact(received, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new ArgumentException("The received date must be yyyy-MM-dd.");
            var (panel, grades) = ValidatedPanelAndGrades(survey);
            if (GetProficiencyCases().Exists(c => string.Equals(c.Program, program, StringComparison.Ordinal) &&
                                                 string.Equals(c.SurveyId, surveyId, StringComparison.Ordinal) &&
                                                 string.Equals(c.SpecimenId, specimen, StringComparison.Ordinal)))
                throw new ArgumentException($"{program} {surveyId} {specimen} is already recorded.");
            var now = ProficiencyNow();
            int id;
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"
                    INSERT INTO proficiency_surveys (program, survey_id, specimen_id, received_date, technologist, panel_json, grades_json,
                        created_by, created_at)
                    VALUES ($program, $survey, $specimen, $received, $tech, $panel, $grades, $by, $at);
                    SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$program", program);
                cmd.Parameters.AddWithValue("$survey", surveyId);
                cmd.Parameters.AddWithValue("$specimen", specimen);
                cmd.Parameters.AddWithValue("$received", (object?)received ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$tech", tech);
                cmd.Parameters.AddWithValue("$panel", panel);
                cmd.Parameters.AddWithValue("$grades", grades);
                cmd.Parameters.AddWithValue("$by", Session.CurrentLogin);
                cmd.Parameters.AddWithValue("$at", now);
                id = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            AppendAudit("add_proficiency_case", "proficiency_survey", id.ToString(CultureInfo.InvariantCulture), null, null,
                JsonSerializer.Serialize(new { program, survey = surveyId, specimen, received, technologist = tech, panel, grades }));
            return id;
        }

        /// <summary>
        /// Changes the technologist, received date, panel or grades of a case still in testing. Refused once
        /// the answer is recorded. Audited (<c>edit_proficiency_case</c>) with the values before and after.
        /// </summary>
        public void UpdateProficiencyCase(ProficiencySurveyCase survey)
        {
            EnsureCanRecord();
            ArgumentNullException.ThrowIfNull(survey);
            EnsureNotTrainingForProficiency();
            var before = GetProficiencyCase(survey.Id) ?? throw new ArgumentException($"Survey case {survey.Id} was not found.");
            if (before.IsAnswered)
                throw new InvalidOperationException("The laboratory's answer is recorded; the panel and grades of this survey case can no longer change.");
            var tech = (survey.Technologist ?? string.Empty).Trim();
            if (tech.Length == 0 || tech.Length > 128) throw new ArgumentException("The technologist login is required.");
            var received = ProficiencyText(survey.ReceivedDate, "received date");
            if (received != null && !DateTime.TryParseExact(received, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new ArgumentException("The received date must be yyyy-MM-dd.");
            var (panel, grades) = ValidatedPanelAndGrades(survey);
            if (tech == before.Technologist && received == before.ReceivedDate && panel == before.PanelJson && grades == before.GradesJson)
                return;
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"UPDATE proficiency_surveys SET technologist = $tech, received_date = $received, panel_json = $panel,
                    grades_json = $grades WHERE id = $id AND answered_at IS NULL";
                cmd.Parameters.AddWithValue("$tech", tech);
                cmd.Parameters.AddWithValue("$received", (object?)received ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$panel", panel);
                cmd.Parameters.AddWithValue("$grades", grades);
                cmd.Parameters.AddWithValue("$id", survey.Id);
                if (cmd.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException("The survey case changed on another workstation; reopen it.");
            }
            AppendAudit("edit_proficiency_case", "proficiency_survey", survey.Id.ToString(CultureInfo.InvariantCulture), null,
                JsonSerializer.Serialize(new { technologist = before.Technologist, received = before.ReceivedDate, panel = before.PanelJson, grades = before.GradesJson }),
                JsonSerializer.Serialize(new { technologist = tech, received, panel, grades }));
        }

        /// <summary>
        /// Records the laboratory's answer as reported to the provider (once). Needs at least one grade.
        /// Audited (<c>record_proficiency_answer</c>).
        /// </summary>
        public void RecordProficiencyAnswer(int id, string answer, string? comment)
        {
            EnsureCanRecord();
            EnsureNotTrainingForProficiency();
            var before = GetProficiencyCase(id) ?? throw new ArgumentException($"Survey case {id} was not found.");
            if (before.IsAnswered) throw new InvalidOperationException("The laboratory's answer to this survey specimen is already recorded.");
            var text = ProficiencyText(answer, "answer") ?? throw new ArgumentException("Enter the laboratory's answer (the antibodies identified, or \"none\").");
            var note = ProficiencyText(comment, "comment");
            if (!ProficiencyTesting.ParseGrades(before.GradesJson).Exists(g => g.HasAnyGrade))
                throw new InvalidOperationException("Enter and save the grades before recording the answer.");
            var now = ProficiencyNow();
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"UPDATE proficiency_surveys SET lab_answer = $answer, lab_comment = $comment, answered_by = $by, answered_at = $at
                    WHERE id = $id AND answered_at IS NULL";
                cmd.Parameters.AddWithValue("$answer", text);
                cmd.Parameters.AddWithValue("$comment", (object?)note ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$by", Session.CurrentLogin);
                cmd.Parameters.AddWithValue("$at", now);
                cmd.Parameters.AddWithValue("$id", id);
                if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("The answer was recorded on another workstation; reopen the case.");
            }
            AppendAudit("record_proficiency_answer", "proficiency_survey", id.ToString(CultureInfo.InvariantCulture), null, null,
                JsonSerializer.Serialize(new { answer = text, comment = note, answeredAt = now }));
        }

        /// <summary>
        /// Enters the provider's intended (graded) answer and grade (once), after the laboratory's answer.
        /// Audited (<c>record_proficiency_grade</c>) with the comparison.
        /// </summary>
        public void RecordProficiencyGrade(int id, string gradedAnswer, string providerGrade)
        {
            EnsureCanRecord();
            EnsureNotTrainingForProficiency();
            var before = GetProficiencyCase(id) ?? throw new ArgumentException($"Survey case {id} was not found.");
            if (!before.IsAnswered) throw new InvalidOperationException("Record the laboratory's answer before entering the graded answer.");
            if (before.IsGraded) throw new InvalidOperationException("The graded answer of this survey specimen is already entered.");
            var expected = ProficiencyText(gradedAnswer, "graded answer") ?? throw new ArgumentException("Enter the graded (intended) answer, or \"none\".");
            if (Array.IndexOf(ProficiencyGrade.All, providerGrade) < 0)
                throw new ArgumentException("Choose the provider's grade: acceptable, unacceptable or not graded.");
            var now = ProficiencyNow();
            using (var cmd = CreateCommand())
            {
                cmd.CommandText = @"UPDATE proficiency_surveys SET graded_answer = $answer, provider_grade = $grade, graded_by = $by, graded_at = $at
                    WHERE id = $id AND graded_at IS NULL";
                cmd.Parameters.AddWithValue("$answer", expected);
                cmd.Parameters.AddWithValue("$grade", providerGrade);
                cmd.Parameters.AddWithValue("$by", Session.CurrentLogin);
                cmd.Parameters.AddWithValue("$at", now);
                cmd.Parameters.AddWithValue("$id", id);
                if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("The graded answer was entered on another workstation; reopen the case.");
            }
            var comparison = ProficiencyTesting.Compare(before.LabAnswer, expected);
            AppendAudit("record_proficiency_grade", "proficiency_survey", id.ToString(CultureInfo.InvariantCulture), null, null,
                JsonSerializer.Serialize(new { gradedAnswer = expected, grade = providerGrade, agrees = comparison.Agrees, comparison.Missed, comparison.Extra }));
        }

        /// <summary>One survey case, or null.</summary>
        public ProficiencySurveyCase? GetProficiencyCase(int id) =>
            QueryProficiency("WHERE id = $id", id).Find(_ => true);

        /// <summary>Every survey case, newest survey first.</summary>
        public List<ProficiencySurveyCase> GetProficiencyCases() => QueryProficiency("", null);

        private List<ProficiencySurveyCase> QueryProficiency(string where, int? id)
        {
            var list = new List<ProficiencySurveyCase>();
            using var cmd = CreateCommand();
            cmd.CommandText = $@"SELECT id, program, survey_id, specimen_id, received_date, technologist, panel_json, grades_json, lab_answer,
                lab_comment, answered_by, answered_at, graded_answer, provider_grade, graded_by, graded_at, created_by, created_at
                FROM proficiency_surveys {where} ORDER BY created_at DESC, id DESC";
            if (id.HasValue) cmd.Parameters.AddWithValue("$id", id.Value);
            using var r = cmd.ExecuteReader();
            static string? S(DbDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
            while (r.Read())
                list.Add(new ProficiencySurveyCase
                {
                    Id = Convert.ToInt32(r.GetValue(0), CultureInfo.InvariantCulture),
                    Program = r.GetString(1),
                    SurveyId = r.GetString(2),
                    SpecimenId = r.GetString(3),
                    ReceivedDate = S(r, 4),
                    Technologist = r.GetString(5),
                    PanelJson = r.GetString(6),
                    GradesJson = r.GetString(7),
                    LabAnswer = S(r, 8),
                    LabComment = S(r, 9),
                    AnsweredBy = S(r, 10),
                    AnsweredAt = S(r, 11),
                    GradedAnswer = S(r, 12),
                    ProviderGrade = S(r, 13),
                    GradedBy = S(r, 14),
                    GradedAt = S(r, 15),
                    CreatedBy = r.GetString(16),
                    CreatedAt = r.GetString(17),
                });
            return list;
        }
    }
}

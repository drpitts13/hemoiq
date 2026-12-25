using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using HemoIQ.Data;
using HemoIQ.Data.Repositories;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>
    /// The training workspace: a separate database file under <c>AppDataPaths.Root\training\</c>,
    /// marked with its own SQLite application id, created fresh from the embedded known-answer cases
    /// each time training mode starts and deleted when it ends. The laboratory database is never
    /// opened by training screens, and a training file is never accepted as the laboratory database.
    /// </summary>
    public static class TrainingWorkspace
    {
        /// <summary>SQLite <c>PRAGMA application_id</c> of a training database ("HIQT").</summary>
        public const long ApplicationId = 0x48495154;

        public const string FolderName = "training";
        public const string DatabaseFileName = "training.db";

        public static string Folder => Path.Combine(AppDataPaths.Root, FolderName);

        public static string DefaultDatabasePath => Path.Combine(Folder, DatabaseFileName);

        /// <summary>True when <paramref name="path"/> is inside the training folder.</summary>
        public static bool IsTrainingPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            try
            {
                var folder = Path.GetFullPath(Folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                return Path.GetFullPath(path).StartsWith(folder, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return false;
            }
        }

        /// <summary>
        /// Creates a new training database at <paramref name="path"/> (the default training file when
        /// null), replacing any earlier one, marks it, and loads the chosen cases. Returns the path.
        /// </summary>
        public static string Prepare(TrainingCaseLibrary library, IEnumerable<string> caseIds, ISettingsProvider settings,
            string? path = null)
        {
            path ??= DefaultDatabasePath;
            if (!IsTrainingPath(path))
                throw new InvalidOperationException("The training database must be inside the training folder.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Delete(path);
            using var db = new DatabaseService(path, new SessionContext(), settings);
            db.MarkAsTrainingDatabase();
            TrainingCaseBuilder.Build(db, library, caseIds);
            return path;
        }

        /// <summary>Deletes a training database file and its side files. Never touches a file outside the training folder.</summary>
        public static void Delete(string? path = null)
        {
            path ??= DefaultDatabasePath;
            if (!IsTrainingPath(path)) return;
            foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
            {
                try { if (File.Exists(path + suffix)) File.Delete(path + suffix); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AppLog.Info($"Training workspace file {path + suffix} could not be deleted: {ex.Message}");
                }
            }
            var artifacts = Path.Combine(Path.GetDirectoryName(path) ?? ".", Path.GetFileNameWithoutExtension(path) + "-artifacts");
            try { if (Directory.Exists(artifacts)) Directory.Delete(artifacts, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Info($"Training workspace folder {artifacts} could not be deleted: {ex.Message}");
            }
        }
    }

    public enum TrainingVerdict
    {
        Correct,
        PartiallyCorrect,
        Missed,
    }

    /// <summary>The score of one training case.</summary>
    public sealed class TrainingCaseScore
    {
        public string CaseId { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public TrainingVerdict Verdict { get; init; }
        public IReadOnlyList<string> Expected { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> Identified { get; init; } = Array.Empty<string>();
        /// <summary>Expected antibodies the trainee identified.</summary>
        public IReadOnlyList<string> Found { get; init; } = Array.Empty<string>();
        /// <summary>Expected antibodies the trainee did not identify.</summary>
        public IReadOnlyList<string> Missed { get; init; } = Array.Empty<string>();
        /// <summary>Antibodies identified that are not in the known answer.</summary>
        public IReadOnlyList<string> Extra { get; init; } = Array.Empty<string>();
        /// <summary>Expected antibodies the trainee ruled out.</summary>
        public IReadOnlyList<string> WronglyRuledOut { get; init; } = Array.Empty<string>();
        public string Explanation { get; init; } = string.Empty;

        public string VerdictLabel => Verdict switch
        {
            TrainingVerdict.Correct => "Correct",
            TrainingVerdict.PartiallyCorrect => "Partially correct",
            _ => "Missed",
        };

        /// <summary>One line for the competency record.</summary>
        public string DetailLine
        {
            get
            {
                var line = $"{CaseId}: {VerdictLabel}; identified {(Identified.Count == 0 ? "nothing" : string.Join(", ", Identified))}";
                if (Missed.Count > 0) line += "; missed " + string.Join(", ", Missed);
                if (WronglyRuledOut.Count > 0) line += "; wrongly ruled out " + string.Join(", ", WronglyRuledOut);
                if (Extra.Count > 0) line += "; not in the answer " + string.Join(", ", Extra);
                return line;
            }
        }

        /// <summary>The feedback shown to the trainee.</summary>
        public string Feedback
        {
            get
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Case {CaseId} ({Title}): {VerdictLabel.ToUpperInvariant()}");
                sb.AppendLine($"Expected answer: {string.Join(", ", Expected)}");
                sb.AppendLine($"Your identification: {(Identified.Count == 0 ? "none confirmed" : string.Join(", ", Identified))}");
                if (Missed.Count > 0) sb.AppendLine($"Missed antibodies: {string.Join(", ", Missed)}");
                if (WronglyRuledOut.Count > 0) sb.AppendLine($"Wrongly ruled out: {string.Join(", ", WronglyRuledOut)}");
                if (Extra.Count > 0) sb.AppendLine($"Identified but not in the answer: {string.Join(", ", Extra)}");
                sb.AppendLine();
                sb.Append("Why: ").Append(Explanation);
                return sb.ToString();
            }
        }
    }

    /// <summary>Scores a trainee's identification against a case's known answer.</summary>
    public static class TrainingScoring
    {
        private static List<string> Keys(IEnumerable<string> antibodies) =>
            antibodies.Select(PatientHistory.AntibodyKey).OfType<string>().Distinct(StringComparer.Ordinal).ToList();

        /// <summary>
        /// Correct: exactly the expected antibodies identified and none of them ruled out.
        /// Partially correct: at least one expected antibody identified, but another missed, an extra
        /// one called, or an expected one ruled out. Missed: no expected antibody identified.
        /// Antibody names are compared with their antigen case (anti-K is not anti-k).
        /// </summary>
        public static TrainingCaseScore Score(TrainingCase c, IEnumerable<string> identified, IEnumerable<string> ruledOut)
        {
            var expected = Keys(c.Expected);
            var called = Keys(identified);
            var excluded = Keys(ruledOut).ToHashSet(StringComparer.Ordinal);
            var found = expected.Where(e => called.Contains(e, StringComparer.Ordinal)).ToList();
            var missed = expected.Where(e => !called.Contains(e, StringComparer.Ordinal)).ToList();
            var extra = called.Where(a => !expected.Contains(a, StringComparer.Ordinal)).ToList();
            var wrongly = expected.Where(excluded.Contains).ToList();
            var verdict = found.Count == 0 ? TrainingVerdict.Missed
                : missed.Count == 0 && extra.Count == 0 && wrongly.Count == 0 ? TrainingVerdict.Correct
                : TrainingVerdict.PartiallyCorrect;
            return new TrainingCaseScore
            {
                CaseId = c.Id, Title = c.Title, Verdict = verdict, Expected = expected, Identified = called,
                Found = found, Missed = missed, Extra = extra, WronglyRuledOut = wrongly, Explanation = c.Explanation,
            };
        }

        /// <summary>Session score: correct cases count 1, partial ½, as a whole percentage.</summary>
        public static int ScorePercent(IReadOnlyCollection<TrainingCaseScore> scores) =>
            scores.Count == 0 ? 0 : (int)Math.Round(100.0 * (scores.Count(s => s.Verdict == TrainingVerdict.Correct)
                + 0.5 * scores.Count(s => s.Verdict == TrainingVerdict.PartiallyCorrect)) / scores.Count, MidpointRounding.AwayFromZero);

        /// <summary>The competency record for a finished session (case ids and scores only).</summary>
        public static CompetencyRecord Record(string traineeLogin, IReadOnlyList<TrainingCaseScore> scores, DateTime completed) => new()
        {
            TraineeLogin = traineeLogin,
            CompletedAt = completed.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            Cases = string.Join("; ", scores.Select(s => s.CaseId)),
            CaseCount = scores.Count,
            CorrectCount = scores.Count(s => s.Verdict == TrainingVerdict.Correct),
            PartialCount = scores.Count(s => s.Verdict == TrainingVerdict.PartiallyCorrect),
            MissedCount = scores.Count(s => s.Verdict == TrainingVerdict.Missed),
            ScorePercent = ScorePercent(scores),
            Detail = string.Join(Environment.NewLine, scores.Select(s => s.DetailLine)),
        };

        /// <summary>Competency records as CSV (invariant culture), for the Competency Results export.</summary>
        public static string ToCsv(IEnumerable<CompetencyRecord> records)
        {
            static string Q(string v) => "\"" + (v ?? string.Empty).Replace("\"", "\"\"") + "\"";
            var sb = new StringBuilder();
            sb.AppendLine("Trainee,Completed,Cases,Case count,Correct,Partial,Missed,Score %,Recorded by,Detail");
            foreach (var r in records)
                sb.AppendLine(string.Join(",", Q(r.TraineeLogin), Q(r.CompletedAt), Q(r.Cases),
                    r.CaseCount.ToString(CultureInfo.InvariantCulture), r.CorrectCount.ToString(CultureInfo.InvariantCulture),
                    r.PartialCount.ToString(CultureInfo.InvariantCulture), r.MissedCount.ToString(CultureInfo.InvariantCulture),
                    r.ScorePercent.ToString(CultureInfo.InvariantCulture), Q(r.RecordedBy), Q(r.Detail.Replace(Environment.NewLine, " | "))));
            return sb.ToString();
        }
    }

    /// <summary>
    /// One competency session in training mode: the trainee, the chosen cases, and their scores.
    /// Registered in the training window's service container. Its only link to the laboratory
    /// database is <see cref="ICompetencyRepository"/>, used once to record the result.
    /// </summary>
    public sealed class TrainingSession
    {
        private readonly ICompetencyRepository _results;
        private readonly Dictionary<string, TrainingCaseScore> _scores = new(StringComparer.Ordinal);

        public TrainingSession(ICompetencyRepository laboratoryResults, TrainingCaseLibrary library,
            IReadOnlyList<string> caseIds, string traineeLogin, string databasePath)
        {
            _results = laboratoryResults ?? throw new ArgumentNullException(nameof(laboratoryResults));
            if (laboratoryResults.IsTrainingDatabase)
                throw new InvalidOperationException("Competency results must go to the laboratory database.");
            Library = library;
            CaseIds = caseIds;
            TraineeLogin = traineeLogin;
            DatabasePath = databasePath;
        }

        public TrainingCaseLibrary Library { get; }
        public IReadOnlyList<string> CaseIds { get; }
        public string TraineeLogin { get; }
        public string DatabasePath { get; }
        public bool Finished { get; private set; }

        public IEnumerable<TrainingCase> Cases => CaseIds.Select(Library.Find).OfType<TrainingCase>();

        public IReadOnlyDictionary<string, TrainingCaseScore> Scores => _scores;

        public bool AllScored => CaseIds.All(_scores.ContainsKey);

        /// <summary>
        /// Scores a case from the training database: the trainee's confirmed identification, and the
        /// antibodies ruled out (the stored rule-outs of the last analysis, or the trainee's own list).
        /// A case scored again replaces its earlier score.
        /// </summary>
        public TrainingCaseScore ScoreCase(DatabaseService trainingDb, string caseId, IEnumerable<string>? ruledOut = null)
        {
            if (!trainingDb.IsTrainingDatabase) throw new InvalidOperationException("Cases are scored from the training workspace only.");
            if (Finished) throw new InvalidOperationException("This competency session is already recorded.");
            var c = Library.Find(caseId) ?? throw new ArgumentException($"Unknown training case {caseId}.");
            var specimen = trainingDb.GetSpecimen(c.Accession) ?? throw new ArgumentException($"Training specimen {c.Accession} is missing.");
            var excluded = ruledOut ?? trainingDb.GetSpecimenRuleouts(c.Accession).Select(r => r.Antibody);
            var score = TrainingScoring.Score(c, FinalAntibodyParser.Split(specimen.FinalAntibodies), excluded);
            _scores[c.Id] = score;
            return score;
        }

        /// <summary>Records the session result in the laboratory database. Every case must be scored first.</summary>
        public CompetencyRecord Finish(DateTime now)
        {
            if (Finished) throw new InvalidOperationException("This competency session is already recorded.");
            if (!AllScored) throw new InvalidOperationException("Score every case before finishing the session.");
            var record = TrainingScoring.Record(TraineeLogin, CaseIds.Select(id => _scores[id]).ToList(), now);
            record.Id = _results.AddCompetencyRecord(record);
            Finished = true;
            return record;
        }
    }
}

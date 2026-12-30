using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Validation.Study;

namespace HemoIQ.Validation
{
    /// <summary>One self-test check: an id for the validation file, what it checks, and the outcome.</summary>
    public sealed record SelfTestCheck(string Id, string Name, bool Passed, string Detail, TimeSpan Elapsed);

    /// <summary>A study score: the release baseline the self-test compares with, or the result of a run.</summary>
    public sealed record StudyScore(int Correct, int Partial, int Missed, int FalseRuleOuts)
    {
        public int Total => Correct + Partial + Missed;
    }

    /// <summary>The outcome of <see cref="SelfTest.Run"/>.</summary>
    public sealed class SelfTestResult
    {
        public DateTime StartedAt { get; init; }
        public TimeSpan Duration { get; init; }
        public IReadOnlyList<SelfTestCheck> Checks { get; init; } = Array.Empty<SelfTestCheck>();
        public StudyScore? Study { get; init; }
        /// <summary>Scenarios that were Correct in the release baseline and are not Correct in this run.</summary>
        public IReadOnlyList<string> StudyRegressions { get; init; } = Array.Empty<string>();
        public bool StudySkipped { get; init; }
        public bool Passed => Checks.Count > 0 && Checks.All(c => c.Passed);

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.AppendLine(CultureInfo.InvariantCulture, $"HemoIQ {SoftwareIdentity.Version} self-test, {StartedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"Result: {(Passed ? "PASSED" : "FAILED")} ({Checks.Count(c => c.Passed)}/{Checks.Count} checks, {Duration.TotalSeconds:0.0} s)");
            if (StudySkipped) sb.AppendLine("Antibody study: not run (--skip-study).");
            sb.AppendLine();
            foreach (var c in Checks)
                sb.AppendLine(CultureInfo.InvariantCulture, $"{(c.Passed ? "PASS" : "FAIL")}  {c.Id}  {c.Name}: {c.Detail} ({c.Elapsed.TotalMilliseconds:0} ms)");
            return sb.ToString();
        }
    }

    /// <summary>
    /// The built-in self-test (#45, #46): known-answer checks and the antibody identification study, run
    /// inside the application on in-memory databases. It never opens the laboratory database, writes
    /// no file and changes no setting; the command line (<c>--self-test</c>) and the validation report
    /// use it as operational-qualification evidence.
    /// <para>
    /// Analysis reads the workstation's Preferences: from the command line those are the defaults
    /// (no settings file is read), which is what <see cref="StudyBaseline"/> was measured with.
    /// </para>
    /// </summary>
    public static class SelfTest
    {
        private static readonly Lazy<IReadOnlyDictionary<string, StudyVerdict>> EmbeddedBaseline =
            new(() => Study.StudyBaseline.Embedded());

        /// <summary>
        /// The study score of this release: counted from the per-scenario baseline embedded in the program
        /// (Validation/Study/study-baseline.txt, the same file the study test gates on; docs/antibody-study/report.md
        /// shows the same score). The self-test fails when the installed software does worse: fewer correct,
        /// more missed, a baseline-Correct scenario no longer Correct, or any present antibody ruled out on clean
        /// readings (the study's planted reading errors, <see cref="StudyScenario.HasPlantedReadingError"/>, are
        /// meant to provoke false rule-outs and are gated by their per-scenario verdicts instead).
        /// </summary>
        public static StudyScore StudyBaseline
        {
            get
            {
                var b = EmbeddedBaseline.Value;
                return new StudyScore(b.Values.Count(v => v == StudyVerdict.Correct), b.Values.Count(v => v == StudyVerdict.Partial),
                    b.Values.Count(v => v == StudyVerdict.Miss), 0);
            }
        }

        /// <summary>The verdict of every scenario in the embedded release baseline.</summary>
        public static IReadOnlyDictionary<string, StudyVerdict> StudyBaselineVerdicts => EmbeddedBaseline.Value;

        /// <summary>
        /// Known-answer cases from the study: the scenario and the verdict this release must give.
        /// Anti-K on panel A has only two K+ cells: it cannot meet 3+3 but meets the default "Either" rule
        /// through Fisher p ≤ 0.05. Anti-e on panel A is the negative control: panel A has a single e-negative
        /// cell, so neither rule is met and it must stay Partial (suspected, not identified).
        /// </summary>
        public static IReadOnlyList<(string ScenarioId, StudyVerdict Expected, string What)> KnownAnswers { get; } = new[]
        {
            ("B1-03", StudyVerdict.Correct, "anti-C with dosage"),
            ("B1-04", StudyVerdict.Correct, "anti-E"),
            ("B1-10", StudyVerdict.Correct, "anti-Fya"),
            ("B1-15", StudyVerdict.Correct, "anti-S"),
            ("B1-17", StudyVerdict.Correct, "cold anti-M"),
            ("B1-08", StudyVerdict.Correct, "anti-K with only two K+ cells meets the default rule through Fisher p ≤ 0.05"),
            ("B1-07", StudyVerdict.Partial, "anti-e with a single e-negative cell is suspected but not identified (no rule met)"),
        };

        /// <summary>An empty database in memory, with its own session and default settings.</summary>
        public static DatabaseService OpenScratchDatabase() =>
            new(":memory:", new SessionContext(), AppSettings.Instance);

        public static SelfTestResult Run(bool includeStudy = true, IProgress<string>? progress = null)
        {
            var started = DateTime.Now;
            var total = Stopwatch.StartNew();
            var checks = new List<SelfTestCheck>();
            StudyScore? study = null;
            IReadOnlyList<string> regressions = Array.Empty<string>();

            checks.Add(Check("ST-01", "Embedded reference data", () =>
            {
                var problems = EmbeddedDataValidation.Problems().ToList();
                return (problems.Count == 0, problems.Count == 0 ? "antigen tables, vendor formats and help topics load" : string.Join("; ", problems));
            }, progress));
            checks.Add(Check("ST-02", "Database schema and audit trail", () =>
            {
                using var db = OpenScratchDatabase();
                db.AddSpecimen("SELFTEST-1", "plasma", null);
                var chain = AuditChain.Verify(db);
                var ok = db.SchemaVersion == DatabaseService.LatestSchemaVersion && chain.Intact;
                return (ok, $"schema version {db.SchemaVersion} (expected {DatabaseService.LatestSchemaVersion}); audit chain {(chain.Intact ? "intact" : "BROKEN")}");
            }, progress));
            checks.Add(Check("ST-03", "Antigen names are case-sensitive", () =>
            {
                var ok = !RuleoutPolicy.SameAntibody("anti-K", "anti-k") && RuleoutPolicy.SameAntibody("Anti-K", "anti-K")
                         && !RuleoutPolicy.SameAntibody("anti-C", "anti-c") && !RuleoutPolicy.SameAntibody("anti-E", "anti-e")
                         && !RuleoutPolicy.SameAntibody("anti-S", "anti-s");
                return (ok, "K/k, C/c, E/e and S/s are different antibodies");
            }, progress));
            checks.Add(Check("ST-04", "Reaction grades", () =>
            {
                var ladder = new[] { "0", "w+", "1+", "2+", "3+", "4+" };
                var ordered = ladder.Zip(ladder.Skip(1)).All(p => ReactionGrade.Strength(p.First) < ReactionGrade.Strength(p.Second));
                var ok = ordered && ReactionGrade.IsNegative("0") && ladder.Skip(1).All(ReactionGrade.IsPositive)
                         && ReactionGrade.IsNotTested("NT") && !ReactionGrade.IsPositive("NT");
                return (ok, ok ? "0 < w+ < 1+ < 2+ < 3+ < 4+; 0 negative; NT not tested" : "the grade ladder is wrong");
            }, progress));

            foreach (var (id, expectedVerdict, what) in KnownAnswers)
            {
                checks.Add(Check("KA-" + id, "Known answer: " + what, () =>
                {
                    var scenario = StudyScenarios.All.First(s => s.Id == id);
                    using var db = OpenScratchDatabase();
                    AntibodyStudyRunner.BuildDatabase(db, new[] { scenario });
                    var result = new AntibodyAnalyzer(db).AnalyzeSpecimen(AntibodyStudyRunner.SpecimenId(scenario));
                    var outcome = AntibodyStudyRunner.Score(scenario, result);
                    var ok = outcome.Verdict == expectedVerdict && outcome.FalselyRuledOut.Count == 0;
                    return (ok, $"expected {string.Join(", ", scenario.Expected)}: verdict {outcome.Verdict} (expected {expectedVerdict})" +
                                (outcome.FalselyRuledOut.Count > 0 ? "; falsely ruled out " + string.Join(", ", outcome.FalselyRuledOut) : "") +
                                (outcome.Confirmed.Count > 0 ? "; meets 3+3: " + string.Join(", ", outcome.Confirmed) : ""));
                }, progress));
            }

            if (includeStudy)
            {
                checks.Add(Check("ST-STUDY", $"Antibody identification study ({StudyScenarios.All.Count} scenarios)", () =>
                {
                    var outcomes = RunStudyOutcomes(progress);
                    study = ScoreOf(outcomes);
                    regressions = Study.StudyBaseline.Regressions(EmbeddedBaseline.Value, outcomes);
                    var b = StudyBaseline;
                    var ok = regressions.Count == 0 && study.Correct >= b.Correct && study.Missed <= b.Missed && study.FalseRuleOuts == 0;
                    return (ok, $"{study.Correct} correct, {study.Partial} partial, {study.Missed} missed, {study.FalseRuleOuts} false rule-out(s) on clean readings; " +
                                $"release baseline {b.Correct}/{b.Partial}/{b.Missed}, no false rule-out on clean readings" +
                                (regressions.Count > 0 ? "; regressed: " + string.Join("; ", regressions.Take(5)) : ""));
                }, progress));
            }

            total.Stop();
            return new SelfTestResult
            {
                StartedAt = started, Duration = total.Elapsed, Checks = checks, Study = study, StudySkipped = !includeStudy,
                StudyRegressions = regressions,
            };
        }

        /// <summary>Every study scenario through the real analyzer on one in-memory database: the score.</summary>
        public static StudyScore RunStudy(IProgress<string>? progress = null) => ScoreOf(RunStudyOutcomes(progress));

        /// <summary>Every study scenario through the real analyzer on one in-memory database: the outcome of each.</summary>
        public static IReadOnlyList<StudyOutcome> RunStudyOutcomes(IProgress<string>? progress = null)
        {
            var scenarios = StudyScenarios.All;
            using var db = OpenScratchDatabase();
            AntibodyStudyRunner.BuildDatabase(db, scenarios);
            var analyzer = new AntibodyAnalyzer(db);
            // One copy of the settings for the whole study: a Preferences save part-way through
            // must not score some scenarios under old values and the rest under new ones.
            var settings = AppSettings.Current.Clone();
            var outcomes = new List<StudyOutcome>(scenarios.Count);
            for (var i = 0; i < scenarios.Count; i++)
            {
                var s = scenarios[i];
                outcomes.Add(AntibodyStudyRunner.Score(s, analyzer.AnalyzeSpecimen(AntibodyStudyRunner.SpecimenId(s), updateDb: true, settings)));
                if ((i + 1) % 50 == 0) progress?.Report($"Antibody study: {i + 1}/{scenarios.Count} scenarios");
            }
            return outcomes;
        }

        private static StudyScore ScoreOf(IReadOnlyList<StudyOutcome> outcomes) =>
            new(
                outcomes.Count(o => o.Verdict == StudyVerdict.Correct),
                outcomes.Count(o => o.Verdict == StudyVerdict.Partial),
                outcomes.Count(o => o.Verdict == StudyVerdict.Miss),
                // False rule-outs on clean readings; planted reading errors (round 3 #30) are expected to cause some.
                outcomes.Count(o => o.FalselyRuledOut.Count > 0 && !o.Scenario.HasPlantedReadingError));

        private static SelfTestCheck Check(string id, string name, Func<(bool Ok, string Detail)> body, IProgress<string>? progress)
        {
            progress?.Report($"{id} {name}");
            var sw = Stopwatch.StartNew();
            try
            {
                var (ok, detail) = body();
                return new SelfTestCheck(id, name, ok, detail, sw.Elapsed);
            }
#pragma warning disable CA1031 // A self-test reports any failure of a check as that check's result.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                AppLog.Error($"Self-test check {id} failed", ex);
                return new SelfTestCheck(id, name, false, $"{ex.GetType().Name}: {ex.Message}", sw.Elapsed);
            }
        }
    }
}

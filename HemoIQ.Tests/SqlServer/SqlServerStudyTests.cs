using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Validation.Study;
using HemoIQ.Tests.Infrastructure;
using Xunit.Abstractions;

namespace HemoIQ.Tests.SqlServer;

/// <summary>
/// The antibody identification study on SQL Server (#44): the same scenarios, panels and analyzer
/// as <see cref="AntibodyStudy.AntibodyStudyTests"/>, stored in a LocalDB database. Every scenario's verdict must
/// equal the SQLite run's (the provider must not change any identification); the report is written
/// to TestData/antibody_study_report_sqlserver.md.
/// </summary>
[Trait("Category", LocalDbServer.Category)]
public class SqlServerStudyTests
{
    private readonly ITestOutputHelper _out;

    public SqlServerStudyTests(ITestOutputHelper output) => _out = output;

    [SqlServerSlowFact]
    public void Study_on_sql_server_scores_the_same_as_on_sqlite()
    {
        var scenarios = StudyScenarios.All;
        using var target = new SqlServerTestDatabase(pooled: false);
        var results = new Dictionary<string, AnalysisResult>();
        AntibodyStudyRunner.StudyBuild build;
        using (var db = new DatabaseService(target.Connection, new SessionContext()))
        {
            build = AntibodyStudyRunner.BuildDatabase(db, scenarios);
            var analyzer = new AntibodyAnalyzer(db);
            var settings = AppSettings.Current.Clone(); // one copy for the whole study
            foreach (var s in scenarios)
                results[AntibodyStudyRunner.SpecimenId(s)] = analyzer.AnalyzeSpecimen(AntibodyStudyRunner.SpecimenId(s), updateDb: true, settings);
        }
        var outcomes = scenarios.Select(s => AntibodyStudyRunner.Score(s, results[AntibodyStudyRunner.SpecimenId(s)])).ToList();
        var persistence = AntibodyStudyRunner.VerifyPersistence(
            () => new DatabaseService(target.Connection, new SessionContext()), scenarios, results, build);
        var report = AntibodyStudyRunner.Report(outcomes, persistence, target.Connection.DisplayName);
        var dir = Path.Combine(AppContext.BaseDirectory, "TestData");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "antibody_study_report_sqlserver.md"), report);
        var correct = outcomes.Count(o => o.Verdict == StudyVerdict.Correct);
        var partial = outcomes.Count(o => o.Verdict == StudyVerdict.Partial);
        var missed = outcomes.Count(o => o.Verdict == StudyVerdict.Miss);
        _out.WriteLine($"SQL Server study: {correct} correct / {partial} partial / {missed} missed of {outcomes.Count}");

        Assert.True(persistence.Count == 0, string.Join(Environment.NewLine, persistence));

        // The same scenarios on SQLite: every verdict must match.
        var litePath = Path.Combine(Path.GetTempPath(), $"hemoiq_study_{Guid.NewGuid():N}.db");
        try
        {
            using var lite = new DatabaseService(litePath, new SessionContext());
            AntibodyStudyRunner.BuildDatabase(lite, scenarios);
            var liteAnalyzer = new AntibodyAnalyzer(lite);
            var differ = scenarios
                .Select((s, i) => (s, sqlServer: outcomes[i].Verdict,
                    sqlite: AntibodyStudyRunner.Score(s, liteAnalyzer.AnalyzeSpecimen(AntibodyStudyRunner.SpecimenId(s))).Verdict))
                .Where(x => x.sqlServer != x.sqlite)
                .Select(x => $"{x.s.Id}: SQL Server {x.sqlServer}, SQLite {x.sqlite}")
                .ToList();
            Assert.True(differ.Count == 0, "The provider changed identifications: " + string.Join("; ", differ));
        }
        finally
        {
            try { File.Delete(litePath); } catch (IOException) { }
        }
    }
}

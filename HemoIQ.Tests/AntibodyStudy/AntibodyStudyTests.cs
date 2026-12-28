using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Validation.Study;
using Xunit.Abstractions;

namespace HemoIQ.Tests.AntibodyStudy;

/// <summary>
/// Runs the antibody identification study: realistic panels and antibody scenarios through the
/// real analyzer and database. The test fails when data does not persist, and when accuracy
/// regresses against the committed baseline (<see cref="StudyBaseline"/>: fewer correct
/// scenarios, or a Correct scenario that is no longer Correct). The full report is written to
/// TestData/antibody_study_report.md (or HEMOIQ_STUDY_REPORT).
/// </summary>
[Trait("Category", "Study")]
public class AntibodyStudyTests
{
    private readonly ITestOutputHelper _out;

    public AntibodyStudyTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Study_ScoresScenarios_AndDataPersists()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "TestData");
        Directory.CreateDirectory(dir);
        var dbPath = Path.Combine(dir, "antibody_study.db");
        if (File.Exists(dbPath)) File.Delete(dbPath);

        var scenarios = StudyScenarios.All;
        var results = new Dictionary<string, AnalysisResult>();
        AntibodyStudyRunner.StudyBuild panelIds;
        using (var db = new DatabaseService(dbPath))
        {
            panelIds = AntibodyStudyRunner.BuildDatabase(db, scenarios);
            var analyzer = new AntibodyAnalyzer(db);
            var settings = AppSettings.Current.Clone(); // one copy for the whole study
            foreach (var s in scenarios)
                results[AntibodyStudyRunner.SpecimenId(s)] = analyzer.AnalyzeSpecimen(AntibodyStudyRunner.SpecimenId(s), updateDb: true, settings);
        }

        var outcomes = scenarios
            .Select(s => AntibodyStudyRunner.Score(s, results[AntibodyStudyRunner.SpecimenId(s)]))
            .ToList();
        var persistence = AntibodyStudyRunner.VerifyPersistence(dbPath, scenarios, results, panelIds);
        var report = AntibodyStudyRunner.Report(outcomes, persistence, dbPath);
        var reportPath = Environment.GetEnvironmentVariable("HEMOIQ_STUDY_REPORT")
            ?? Path.Combine(dir, "antibody_study_report.md");
        File.WriteAllText(reportPath, report);
        _out.WriteLine(report);

        Assert.True(persistence.Count == 0, string.Join(Environment.NewLine, persistence));

        var baselinePath = StudyBaseline.DefaultPath();
        if (Environment.GetEnvironmentVariable(StudyBaseline.WriteVariable) == "1")
        {
            File.WriteAllText(baselinePath, StudyBaseline.Format(outcomes));
            _out.WriteLine("Baseline written to " + baselinePath);
            return;
        }
        var regressions = StudyBaseline.Regressions(StudyBaseline.Parse(File.ReadAllLines(baselinePath)), outcomes);
        Assert.True(regressions.Count == 0,
            "The antibody study regressed against " + StudyBaseline.FileName + ":" + Environment.NewLine +
            string.Join(Environment.NewLine, regressions));
    }
}

using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Validation.Study;
using Xunit.Abstractions;

namespace HemoIQ.Tests.AntibodyStudy;

/// <summary>
/// Runs the antibody identification study: realistic panels and antibody scenarios through the
/// real analyzer and database. The test fails only when data does not persist; identification
/// accuracy is reported (TestData/antibody_study_report.md), not asserted, because the study
/// exists to measure it.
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
            foreach (var s in scenarios)
                results[AntibodyStudyRunner.SpecimenId(s)] = analyzer.AnalyzeSpecimen(AntibodyStudyRunner.SpecimenId(s));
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
    }
}

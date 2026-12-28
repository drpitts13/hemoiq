using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>Proficiency-testing (CAP survey) mode (#50): lifecycle, audit, separation from clinical data, comparison and trend.</summary>
public class ProficiencyTestingTests
{
    /// <summary>An 8-cell panel where cells 1–4 are E+ and 5–8 E-; K on cell 5 only.</summary>
    private static ProficiencyPanel Panel()
    {
        var p = new ProficiencyPanel { Name = "Survey panel", LotNumber = "L-1", Vendor = "V" };
        for (var i = 1; i <= 8; i++)
        {
            var cell = new ProficiencyCell { CellNumber = i.ToString(System.Globalization.CultureInfo.InvariantCulture) };
            foreach (var ag in new[] { "D", "C", "c", "e", "k", "Fya", "Fyb", "Jka", "Jkb", "M", "N", "S", "s" })
                cell.Antigens[ag] = "+";
            cell.Antigens["E"] = i <= 4 ? "+" : "-";
            cell.Antigens["K"] = i == 5 ? "+" : "-";
            if (i == 5) cell.Antigens["k"] = "-";
            p.Cells.Add(cell);
        }
        return p;
    }

    private static ProficiencySurveyCase NewCase(string specimen = "J-01", string tech = "tech1")
    {
        var panel = Panel();
        var grades = ProficiencyTesting.BlankGrades(panel);
        foreach (var g in grades)
        {
            g.IS = "0";
            g.C37 = "0";
            g.AHG = int.Parse(g.CellNumber, System.Globalization.CultureInfo.InvariantCulture) <= 4 ? "2+" : "0";
            g.CC = g.AHG == "0" ? "2+" : "";
        }
        return new ProficiencySurveyCase
        {
            Program = "CAP J", SurveyId = "2026-A", SpecimenId = specimen, ReceivedDate = "2026-03-02", Technologist = tech,
            PanelJson = ProficiencyTesting.ToJson(panel), GradesJson = ProficiencyTesting.ToJson(grades),
        };
    }

    [Fact]
    public void Lifecycle_AddAnswerGrade_IsAudited_AndFixesEachStep()
    {
        using var iso = new IsolatedDatabase();
        var id = iso.Db.AddProficiencyCase(NewCase());
        var c = iso.Db.GetProficiencyCase(id)!;
        Assert.Equal("Testing", c.Status);
        Assert.Equal("tech1", c.Technologist);

        // Still editable while testing.
        c.Technologist = "tech2";
        iso.Db.UpdateProficiencyCase(c);
        Assert.Equal("tech2", iso.Db.GetProficiencyCase(id)!.Technologist);

        Assert.Throws<InvalidOperationException>(() => iso.Db.RecordProficiencyGrade(id, "anti-E", ProficiencyGrade.Acceptable));
        iso.Db.RecordProficiencyAnswer(id, "anti-E", "3+3 met");
        Assert.Throws<InvalidOperationException>(() => iso.Db.RecordProficiencyAnswer(id, "anti-K", null));
        var answered = iso.Db.GetProficiencyCase(id)!;
        answered.Technologist = "tech3";
        Assert.Throws<InvalidOperationException>(() => iso.Db.UpdateProficiencyCase(answered));

        Assert.Throws<ArgumentException>(() => iso.Db.RecordProficiencyGrade(id, "anti-E", "excellent"));
        iso.Db.RecordProficiencyGrade(id, "Anti-E", ProficiencyGrade.Acceptable);
        Assert.Throws<InvalidOperationException>(() => iso.Db.RecordProficiencyGrade(id, "anti-E", ProficiencyGrade.Acceptable));
        var graded = iso.Db.GetProficiencyCase(id)!;
        Assert.Equal("Graded", graded.Status);
        Assert.Equal("Agrees", graded.Agreement);

        var actions = iso.Db.GetAuditEventsForEntity("proficiency_survey", id.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Select(e => e.Action).ToList();
        foreach (var action in new[] { "add_proficiency_case", "edit_proficiency_case", "record_proficiency_answer", "record_proficiency_grade" })
            Assert.Single(actions, action);
    }

    [Fact]
    public void Validation_RefusesDuplicates_BadGrades_AndMissingPanel()
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddProficiencyCase(NewCase());
        Assert.Throws<ArgumentException>(() => iso.Db.AddProficiencyCase(NewCase()));
        var bad = NewCase("J-02");
        var grades = ProficiencyTesting.ParseGrades(bad.GradesJson);
        grades[0].AHG = "lots";
        bad.GradesJson = ProficiencyTesting.ToJson(grades);
        Assert.Contains("not a reaction grade", Assert.Throws<ArgumentException>(() => iso.Db.AddProficiencyCase(bad)).Message);
        var noPanel = NewCase("J-03");
        noPanel.PanelJson = "{}";
        Assert.Throws<ArgumentException>(() => iso.Db.AddProficiencyCase(noPanel));
        Assert.Throws<ArgumentException>(() => iso.Db.AddProficiencyCase(NewCase("")));
    }

    [Fact]
    public void SurveyCases_AreNotClinicalSpecimens()
    {
        using var iso = new IsolatedDatabase();
        var specimensBefore = iso.Db.GetAllSpecimens().Count;
        var id = iso.Db.AddProficiencyCase(NewCase());
        iso.Db.RecordProficiencyAnswer(id, "anti-E", null);
        _ = ProficiencyTesting.Analyze(iso.Db.GetProficiencyCase(id)!);
        Assert.Equal(specimensBefore, iso.Db.GetAllSpecimens().Count);
        Assert.Empty(iso.Db.GetAllPanels().Where(p => p.Name == "Survey panel"));
        Assert.DoesNotContain("proficiency_surveys", HemoIQ.Data.DatabaseService.ArchiveSelection.Select(a => a.Table));
        Assert.Contains("proficiency_surveys", HemoIQ.Data.DatabaseService.TablesNotArchived.Keys);
    }

    [Fact]
    public void ReadOnlyUser_CannotRecordSurveys()
    {
        using var iso = new IsolatedDatabase();
        iso.As("adm", () =>
        {
            iso.Db.SaveUser(new AppUser { Login = "adm", Initials = "AD", Role = UserRole.Administrator });
            iso.Db.SaveUser(new AppUser { Login = "view", Initials = "VW", Role = UserRole.ReadOnly });
        });
        iso.As("view", () => Assert.Throws<UnauthorizedAccessException>(() => iso.Db.AddProficiencyCase(NewCase())));
        Assert.Empty(iso.Db.GetProficiencyCases());
    }

    [Fact]
    public void TrainingWorkspace_RefusesSurveys()
    {
        var path = Path.Combine(TrainingWorkspace.Folder, $"training_pt_{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(TrainingWorkspace.Folder);
        try
        {
            using var db = new HemoIQ.Data.DatabaseService(path, new SessionContext());
            db.MarkAsTrainingDatabase();
            Assert.Contains("training workspace", Assert.Throws<InvalidOperationException>(() => db.AddProficiencyCase(NewCase())).Message);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            TrainingWorkspace.Delete(path);
        }
    }

    [Fact]
    public void Analyze_RunsInMemory_AndSuggestsTheAntibody()
    {
        var result = ProficiencyTesting.Analyze(NewCase());
        Assert.NotNull(result);
        Assert.True(result!.Suspected.ContainsKey("anti-E"), "anti-E should be suspected: " + string.Join(", ", result.Suspected.Keys));
        Assert.True(result.RuledOut.ContainsKey("anti-K"), "ruled out: " + string.Join(", ", result.RuledOut.Keys));
        var text = ProficiencyTesting.DescribeEvidence(result);
        Assert.Contains("not the answer", text);
        Assert.Contains("anti-E", text);
        Assert.Null(ProficiencyTesting.Analyze(new ProficiencySurveyCase()));
    }

    [Theory]
    [InlineData("anti-E; anti-K", "Anti-K, anti-E", true)]
    [InlineData("anti-K", "anti-k", false)]
    [InlineData("none", "No antibody detected", true)]
    [InlineData("Negative", "", true)]
    [InlineData("anti-E", "none", false)]
    [InlineData("anti-E", "anti-E; anti-c", false)]
    public void Compare_IsCaseSensitiveByAntigen_AndUnderstandsNone(string lab, string graded, bool agrees)
    {
        var c = ProficiencyTesting.Compare(lab, graded);
        Assert.Equal(agrees, c.Agrees);
        if (!agrees) Assert.StartsWith("The answers differ.", c.Summary);
    }

    [Fact]
    public void Trend_CountsGradedCasesPerTechnologist_OverallAndPerYear()
    {
        static ProficiencySurveyCase Graded(string tech, string at, string lab, string graded, string grade) => new()
        {
            Technologist = tech, AnsweredAt = at, GradedAt = at, LabAnswer = lab, GradedAnswer = graded, ProviderGrade = grade,
        };
        var cases = new[]
        {
            Graded("amy", "2025-05-01 10:00", "anti-E", "anti-E", ProficiencyGrade.Acceptable),
            Graded("amy", "2026-05-01 10:00", "anti-K", "anti-k", ProficiencyGrade.Unacceptable),
            Graded("bob", "2026-06-01 10:00", "none", "none", ProficiencyGrade.Acceptable),
            new ProficiencySurveyCase { Technologist = "bob" }, // not graded yet: not counted
        };
        var rows = ProficiencyTesting.Trend(cases);
        var amy = rows.Single(r => r.Technologist == "amy" && r.Period == "All");
        Assert.Equal(2, amy.Graded);
        Assert.Equal(1, amy.Acceptable);
        Assert.Equal(1, amy.Agreeing);
        Assert.Equal(50, amy.AcceptablePercent);
        Assert.Equal(new[] { "All", "2026", "2025" }, rows.Where(r => r.Technologist == "amy").Select(r => r.Period));
        Assert.Equal(1, rows.Single(r => r.Technologist == "bob" && r.Period == "All").Graded);
        Assert.Contains("\"amy\"", ProficiencyTesting.ToCsv(cases));
    }

    [Fact]
    public void Snapshot_KeepsTheTypingsOfTheTestedPanel_CaseSensitively()
    {
        using var iso = new IsolatedDatabase();
        var panelId = iso.Db.AddPanel("Lab panel", "LOT-9", "V", 3, null, true);
        var cells = iso.Db.GetPanelCells(panelId);
        iso.Db.UpdatePanelCellAntigen(cells[0].Id, "K", "+");
        iso.Db.UpdatePanelCellAntigen(cells[0].Id, "k", "-");
        var snap = ProficiencyTesting.Snapshot(iso.Db.GetPanel(panelId)!, iso.Db.GetPanelCells(panelId));
        var round = ProficiencyTesting.ParsePanel(ProficiencyTesting.ToJson(snap));
        Assert.Equal("+", round.Cells[0].Antigens["K"]);
        Assert.Equal("-", round.Cells[0].Antigens["k"]);
        Assert.Contains(ProficiencyTesting.BlankGrades(round), g => g.CellNumber == "AC");
    }
}

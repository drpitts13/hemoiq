using System.Runtime.CompilerServices;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;
using HemoIQ.Views;

namespace HemoIQ.Tests;

/// <summary>
/// "Why" tooltips (round 2 #39): candidate rows, rule-out rows, heat-map boxes and slashed antigen cells
/// show the Explain Analysis text of the analysis itself (no logic of their own).
/// </summary>
[Collection("PersistentDatabase")]
public class WhyTooltipTests
{
    private const string Panel = "Why panel";

    /// <summary>Cells 1–2 E+ react (AHG 3+); cells 3–4 E− do not. K+k− on every cell, so cells 3 and 4 count against anti-K.</summary>
    private static void Seed(IsolatedDatabase iso, string accession)
    {
        iso.Db.AddSpecimen(accession, "serum", null);
        var panelId = iso.Db.AddPanel(Panel, "W1", "V", 4, null, false);
        iso.Db.LinkSpecimenPanel(accession, panelId);
        foreach (var (cell, value) in iso.Db.GetPanelCells(panelId).Zip(new[] { "+", "+", "-", "-" }))
        {
            iso.Db.UpdatePanelCellAntigen(cell.Id, "E", value);
            iso.Db.UpdatePanelCellAntigen(cell.Id, "e", "+");
            iso.Db.UpdatePanelCellAntigen(cell.Id, "K", "+");
            iso.Db.UpdatePanelCellAntigen(cell.Id, "k", "-");
        }
        iso.Db.SaveReaction(accession, panelId, "1", "0", "0", "3+", "NT");
        iso.Db.SaveReaction(accession, panelId, "2", "0", "0", "3+", "NT");
        iso.Db.SaveReaction(accession, panelId, "3", "0", "0", "0", "2+");
        iso.Db.SaveReaction(accession, panelId, "4", "0", "0", "0", "2+");
        iso.Analyzer.AnalyzeSpecimen(accession);
    }

    private static MainViewModel DetachedMain() =>
        (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));

    private static string Flat(string s) => string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public void CandidateAndRuleoutRows_CarryTheExplainAnalysisNarrative()
    {
        using var iso = new IsolatedDatabase();
        Seed(iso, "WHY-1");
        var result = iso.Analyzer.AnalyzeSpecimen("WHY-1", updateDb: false);
        Assert.NotEmpty(result.CandidateExplanations);

        foreach (var row in AnalysisRowMapper.SuspectedRows(result))
        {
            var exp = result.CandidateExplanations.Single(e => RuleoutPolicy.SameAntibody(e.Antibody, row.Antibody));
            Assert.Equal(WhyTooltip.Wrap(WhyTooltip.Text(exp)), row.Why);
            Assert.StartsWith(row.Antibody + ":", row.Why);
            Assert.Contains(WhyTooltip.Heading, row.ToolTipText);
            Assert.StartsWith(row.MeetsIdentificationRule ? "Meets" : "Does not yet", row.ToolTipText);
        }
        var ruleouts = AnalysisRowMapper.RuleoutRows(result, 3);
        Assert.NotEmpty(ruleouts);
        foreach (var row in ruleouts)
        {
            Assert.False(string.IsNullOrEmpty(row.Why), row.Antibody);
            // Same words as the Explain tab (wrapping only adds line breaks).
            var exp = WhyTooltip.Find(result, row.Antibody)!;
            Assert.StartsWith(Flat(row.Why).Replace(WhyTooltip.MoreText, "", StringComparison.Ordinal)[..40], Flat(WhyTooltip.Text(exp)));
            Assert.StartsWith(row.Explanation, row.ToolTipText);
        }
    }

    [Fact]
    public void CellWhy_CitesOnlyThatCell_AndTheHeatMapAndReactionsGridShowIt()
    {
        using var iso = new IsolatedDatabase();
        Seed(iso, "WHY-2");
        var result = iso.Analyzer.AnalyzeSpecimen("WHY-2", updateDb: false);
        var exp = WhyTooltip.Find(result, "K");
        Assert.NotNull(exp);
        Assert.Contains(exp!.RuleoutCells, l => WhyTooltip.CitesCell(l, Panel, "3"));

        var cell3 = WhyTooltip.ForCell(result, "K", Panel, "3")!;
        Assert.StartsWith("anti-K:", cell3);
        Assert.Contains($"{Panel} cell 3 (", cell3);
        Assert.DoesNotContain($"{Panel} cell 4 (", cell3);
        Assert.Null(WhyTooltip.ForCell(result, "Lua-not-an-antigen", Panel, "3"));
        Assert.False(WhyTooltip.CitesCell($"{Panel} cell 13 (homozygous)", Panel, "3"));

        // Heat map: the box's own reason, then the Explain Analysis lines about that cell.
        var analysis = new AnalysisViewModel(iso.Db, iso.Analyzer, DetachedMain());
        Assert.Equal("WHY-2", analysis.SelectedSpecimen?.AccessionNumber);
        var row3 = analysis.HeatMap.Rows.Single(r => r.CellNumber == "3");
        var kIndex = analysis.HeatMap.Antigens.IndexOf("K");
        Assert.True(kIndex >= 0);
        Assert.Contains(WhyTooltip.Heading, row3.Cells[kIndex].Why);
        Assert.Contains($"{Panel} cell 3 (", row3.Cells[kIndex].Why);

        // Reactions grid: a slashed K on cell 3 explains itself from the saved analysis.
        var reactions = new ReactionsViewModel(iso.Db, iso.Analyzer, DetachedMain());
        var row = reactions.Rows.Single(r => r.CellNumber == "3");
        Assert.Contains("K", row.SlashedAntigens);
        var tip = AntigenSlashCell.ToolTipText(row, "K");
        Assert.Contains(WhyTooltip.Heading, tip);
        Assert.Contains($"{Panel} cell 3 (", tip);
        // Not slashed: just the typing note.
        var cell1 = reactions.Rows.Single(r => r.CellNumber == "1");
        Assert.Equal(cell1.AntigenNote("K"), AntigenSlashCell.ToolTipText(cell1, "K"));
    }

    [Fact]
    public void WithoutASavedAnalysis_TheSlashSaysHowToGetOne()
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("WHY-3", "serum", null);
        var panelId = iso.Db.AddPanel(Panel, "W3", "V", 2, null, false);
        iso.Db.LinkSpecimenPanel("WHY-3", panelId);
        foreach (var cell in iso.Db.GetPanelCells(panelId))
        {
            iso.Db.UpdatePanelCellAntigen(cell.Id, "K", "+");
            iso.Db.UpdatePanelCellAntigen(cell.Id, "k", "-");
        }
        iso.Db.SaveReaction("WHY-3", panelId, "1", "0", "0", "0", "2+");
        var reactions = new ReactionsViewModel(iso.Db, iso.Analyzer, DetachedMain());
        var row = reactions.Rows.Single(r => r.CellNumber == "1");
        Assert.Contains("K", row.SlashedAntigens);
        Assert.Null(reactions.LastAnalysisForWhy());
        Assert.Contains("Save & Analyze", AntigenSlashCell.ToolTipText(row, "K"));
    }

    [Fact]
    public void Wrap_BreaksLongLines_EvenWithoutSpaces_AndCapsTheLength()
    {
        var wrapped = WhyTooltip.Wrap(new string('x', 250) + " " + string.Join(" ", Enumerable.Repeat("word", 60)), width: 50);
        Assert.All(wrapped.Split(Environment.NewLine), l => Assert.True(l.Length <= 52, l));
        var many = WhyTooltip.Wrap(string.Join("\n", Enumerable.Range(1, 100).Select(i => "line " + i)), maxLines: 10);
        var lines = many.Split(Environment.NewLine);
        Assert.Equal(10, lines.Length);
        Assert.Equal(WhyTooltip.MoreText, lines[^1]);
        Assert.Equal("hint", WhyTooltip.Compose("hint", null));
        Assert.Equal("hint" + Environment.NewLine + Environment.NewLine + WhyTooltip.Heading + Environment.NewLine + "why", WhyTooltip.Compose("hint", "why"));
    }
}

using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>
/// The pieces split out of AnalysisViewModel: the result-to-row mapping, the summary text,
/// the Confirm ID prompts, and the Suggestions pane.
/// </summary>
public class AnalysisExtractedLogicTests
{
    private static AnalysisResult AnalyzeTwoPlusTwoAntiE(IsolatedDatabase iso, string specimenId)
    {
        iso.Db.AddSpecimen(specimenId, "serum", null);
        var panelId = iso.Db.AddPanel("P", "L", "V", 4, null, false);
        iso.Db.LinkSpecimenPanel(specimenId, panelId);
        var cells = iso.Db.GetPanelCells(panelId);
        foreach (var (cell, value) in cells.Zip(new[] { "+", "+", "-", "-" }))
            iso.Db.UpdatePanelCellAntigen(cell.Id, "E", value);
        iso.Db.SaveReaction(specimenId, panelId, "1", "0", "0", "3+", "NT");
        iso.Db.SaveReaction(specimenId, panelId, "2", "0", "0", "3+", "NT");
        iso.Db.SaveReaction(specimenId, panelId, "3", "0", "0", "0", "2+");
        iso.Db.SaveReaction(specimenId, panelId, "4", "0", "0", "0", "2+");
        return iso.Analyzer.AnalyzeSpecimen(specimenId);
    }

    [Fact]
    public void RowMapper_SuspectedRows_AreMostProbableFirst_WithTheResultsStatistics()
    {
        using var iso = new IsolatedDatabase();
        var result = AnalyzeTwoPlusTwoAntiE(iso, "MAP-1");
        var rows = AnalysisRowMapper.SuspectedRows(result);

        Assert.Equal(result.Suspected.OrderByDescending(x => x.Value).Select(x => x.Key), rows.Select(r => r.Antibody));
        var top = rows.First();
        Assert.Equal($"{result.Suspected[top.Antibody] * 100:F1}%", top.Score);
        Assert.Equal(result.SuspectedStatistics[top.Antibody].MeetsIdentificationRule, top.MeetsIdentificationRule);
    }

    [Fact]
    public void RowMapper_RuleoutRows_PutMetCriteriaFirst()
    {
        using var iso = new IsolatedDatabase();
        var result = AnalyzeTwoPlusTwoAntiE(iso, "MAP-2");
        var rows = AnalysisRowMapper.RuleoutRows(result, defaultRequired: 3);

        Assert.Equal(result.RuleoutEvaluations.Count, rows.Count);
        var firstPending = rows.FindIndex(r => !r.MeetsRequired);
        if (firstPending >= 0)
            Assert.All(rows.Skip(firstPending), r => Assert.False(r.MeetsRequired));
        Assert.All(rows.Where(r => r.MeetsRequired), r => Assert.Equal("Ruled out", r.Status));
    }

    [Fact]
    public void RowMapper_RuleoutRows_FallBackToCounts_WithoutEvaluations()
    {
        var result = new AnalysisResult();
        result.RuledOut["anti-K"] = 3;
        result.RuledOut["anti-E"] = 1;

        var rows = AnalysisRowMapper.RuleoutRows(result, defaultRequired: 3);
        Assert.Equal(new[] { "anti-E", "anti-K" }, rows.Select(r => r.Antibody));
        Assert.True(rows[1].MeetsRequired);
        Assert.False(rows[0].MeetsRequired);

        result.Acs.RequiredRuleoutCount = 1;
        Assert.All(AnalysisRowMapper.RuleoutRows(result, defaultRequired: 3), r => Assert.True(r.MeetsRequired));
    }

    [Fact]
    public void RowMapper_TextFields_AreEmptyWithoutFindings_AndOneLinePerFinding()
    {
        var result = new AnalysisResult();
        Assert.Equal("", AnalysisRowMapper.TreatmentComparisonText(result));
        Assert.Equal("", AnalysisRowMapper.AdsorptionScoreExclusionText(result));
        result.AdsorptionScoreExclusions.Add("one");
        result.AdsorptionScoreExclusions.Add("two");
        Assert.Equal("one" + Environment.NewLine + "two", AnalysisRowMapper.AdsorptionScoreExclusionText(result));
    }

    [Fact]
    public void RowMapper_EvidenceRows_AreEmptyForAnUnknownAntibody()
    {
        var (supporting, conflicting) = AnalysisRowMapper.EvidenceRowsFor(new AnalysisResult(), "anti-Q");
        Assert.Empty(supporting);
        Assert.Empty(conflicting);
    }

    [Fact]
    public void SummaryBuilder_ListsSuspectedAndRuledOut_AndSaysNothingSuspectedOnlyWhenTrue()
    {
        using var iso = new IsolatedDatabase();
        var result = AnalyzeTwoPlusTwoAntiE(iso, "SUM-1");
        var text = AnalysisSummaryBuilder.Build(result);

        Assert.StartsWith("=== Analysis Results: SUM-1 ===", text, StringComparison.Ordinal);
        if (result.Suspected.Count > 0)
        {
            Assert.Contains("SUSPECTED ANTIBODIES:", text, StringComparison.Ordinal);
            Assert.DoesNotContain("No antibodies suspected", text, StringComparison.Ordinal);
        }

        var empty = new AnalysisResult { SpecimenId = "SUM-2" };
        var emptyText = AnalysisSummaryBuilder.Build(empty);
        Assert.Contains("No antibodies suspected based on current data.", emptyText, StringComparison.Ordinal);
        Assert.True(AnalysisSummaryBuilder.IncludeNoSuspectedSummary(empty));
    }

    [Fact]
    public void Prompts_AcsException_NamesTheExceptionsWithTheRightVerb()
    {
        var acs = new AcsEvaluation();
        acs.Exceptions.Add(new AcsExceptionAntibody { Antibody = "anti-K" });
        Assert.StartsWith("anti-K has ≥95% probability.", FinalIdentificationPrompts.AcsExceptionPrompt(acs), StringComparison.Ordinal);
        acs.Exceptions.Add(new AcsExceptionAntibody { Antibody = "anti-E" });
        Assert.StartsWith("anti-K, anti-E have ≥95% probability.", FinalIdentificationPrompts.AcsExceptionPrompt(acs), StringComparison.Ordinal);
    }

    [Fact]
    public void SuggestionsPane_ShowsTheFirstFew_UntilExpanded_AndClearCollapses()
    {
        var pane = new SuggestionsPaneViewModel();
        Assert.False(pane.HasSuggestions);
        pane.Show(new[] { "a", "b", "c", "d", "e" });

        Assert.True(pane.HasSuggestions);
        Assert.True(pane.CanToggleSuggestions);
        Assert.Equal(new[] { "a", "b", "c" }, pane.VisibleSuggestionItems);
        Assert.Equal("Show all 5 (+2 more) ▾", pane.SuggestionToggleText);

        pane.ToggleSuggestionsCommand.Execute(null);
        Assert.True(pane.SuggestionsExpanded);
        Assert.Equal(5, pane.VisibleSuggestionItems.Count);
        Assert.Equal("Show fewer ▴", pane.SuggestionToggleText);

        pane.Clear();
        Assert.False(pane.SuggestionsExpanded);
        Assert.False(pane.HasSuggestions);
        Assert.Empty(pane.VisibleSuggestionItems);
    }
}

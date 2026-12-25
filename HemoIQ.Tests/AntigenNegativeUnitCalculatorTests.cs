using HemoIQ.Services;

namespace HemoIQ.Tests;

/// <summary>Item 26: antigen-negative unit frequency calculator.</summary>
public class AntigenNegativeUnitCalculatorTests
{
    [Fact]
    public void Table_LoadsWithSourceAndBothPopulations()
    {
        var table = AntigenFrequencyTable.Default;
        Assert.False(string.IsNullOrWhiteSpace(table.Source));
        Assert.Equal(new[] { "white", "black" }, table.Populations.Select(p => p.Key));
        Assert.Equal(0.91, table.NegativeFraction("K", "white"));
        Assert.Equal(0.70, table.NegativeFraction("E", "white"));
        // Antigen names are case-sensitive: k− is rare, K− is common.
        Assert.True(table.NegativeFraction("k", "white") < 0.01);
    }

    /// <summary>Textbook example: anti-K + anti-E in White donors, 0.91 × 0.70 = 0.637; 2 units → screen about 4.</summary>
    [Fact]
    public void AntiK_AndAntiE_TextbookExample()
    {
        var est = AntigenNegativeUnitCalculator.Estimate(new[] { "K", "E" }, "white", 2);
        Assert.Equal(0.637, est.CombinedFraction!.Value, 6);
        Assert.Equal(4, est.ExpectedUnitsToScreen);
        // Binomial: P(at least 2 of 5) = 0.938, P(at least 2 of 6) = 0.974.
        Assert.Equal(6, est.UnitsFor95Percent);
        Assert.Empty(est.Notes);
        Assert.Contains("about 63.7% of donors are K−, E−", est.Summary);
        Assert.EndsWith("Estimate only.", est.Summary);
    }

    [Fact]
    public void UnknownFrequency_IsReportedAsUnknown_NotGuessed()
    {
        var est = AntigenNegativeUnitCalculator.Estimate(new[] { "K", "k" }, "black", 1);
        Assert.Null(est.CombinedFraction);
        Assert.Null(est.ExpectedUnitsToScreen);
        Assert.Contains("unknown because k has no frequency figure", est.Summary);
    }

    [Fact]
    public void SameSystemAntigens_CarryALinkageNote_AndRareCombinationsSayRareDonor()
    {
        var linked = AntigenNegativeUnitCalculator.Estimate(new[] { "C", "E" }, "white", 1);
        Assert.Contains(linked.Notes, n => n.StartsWith("C and E are in the same blood group system", StringComparison.Ordinal));
        var rare = AntigenNegativeUnitCalculator.Estimate(new[] { "k" }, "white", 1);
        Assert.Contains(rare.Notes, n => n.Contains("rare donor program", StringComparison.Ordinal));
    }

    [Fact]
    public void Report_ReadsFinalIdText_AndNamesTheSource()
    {
        var text = AntigenNegativeUnitCalculator.Report("anti-K; anti-E; anti-Xyz", 2);
        Assert.Contains("Units negative for K−, E−; 2 compatible unit(s) needed.", text);
        Assert.Contains("Not recognized (left out): anti-Xyz.", text);
        Assert.Contains("Source: " + AntigenFrequencyTable.Default.Source, text);
        Assert.StartsWith("Enter at least one antibody", AntigenNegativeUnitCalculator.Report("", 1));
    }

    [Theory]
    [InlineData(0.5, 1, 0.95, 5)]
    [InlineData(1.0, 3, 0.95, 3)]
    public void UnitsForProbability_Binomial(double f, int needed, double p, int expected) =>
        Assert.Equal(expected, AntigenNegativeUnitCalculator.UnitsForProbability(f, needed, p));

    [Fact]
    public void Validation_RejectsBadFractionsAndDuplicates()
    {
        const string json = """
            {"format":"hemoiq-antigen-frequencies","version":1,"source":"s",
             "populations":[{"key":"white","label":"White"}],
             "antigens":[{"antigen":"K","system":"KEL","negative":{"white":1.5}},
                         {"antigen":"K","system":"KEL","negative":{"white":0.9}}]}
            """;
        Assert.Throws<InvalidDataException>(() => AntigenFrequencyTable.Parse(json));
    }
}

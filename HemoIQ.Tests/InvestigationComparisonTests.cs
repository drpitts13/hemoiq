using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

[Collection("PersistentDatabase")]
public class InvestigationComparisonTests
{
    private static InvestigationSnapshot Snap(string acc, string date, string[]? final = null, string? phenotype = null,
        string dat = "Negative", (string, double)[]? suspected = null) => new()
    {
        Accession = acc, Date = date, FinalAntibodies = final ?? Array.Empty<string>(), Phenotype = phenotype, Dat = dat,
        Suspected = suspected ?? Array.Empty<(string, double)>(), Autocontrol = "negative",
    };

    [Fact]
    public void Compare_OrdersOldestFirst_AndMarksRowsThatDiffer()
    {
        var r = InvestigationComparison.Compare(new[]
        {
            Snap("B", "2026-09-01", new[] { "anti-E", "anti-K" }),
            Snap("A", "2026-03-01", new[] { "anti-E" }),
        });
        Assert.Equal(new[] { "A", "B" }, r.Columns.Select(c => c.Accession));
        var final = r.Rows.Single(x => x.Label == "Final identification");
        Assert.True(final.Differs);
        Assert.Equal("anti-E", final.Value(0));
        Assert.Equal("anti-E, anti-K", final.Value(1));
        Assert.False(r.Rows.Single(x => x.Label == "DAT").Differs);
    }

    [Fact]
    public void Compare_NeedsTwoToFourInvestigations()
    {
        Assert.Throws<ArgumentException>(() => InvestigationComparison.Compare(new[] { Snap("A", "2026-01-01") }));
        Assert.Throws<ArgumentException>(() => InvestigationComparison.Compare(
            Enumerable.Range(1, 5).Select(i => Snap("S" + i, $"2026-0{i}-01"))));
    }

    [Fact]
    public void Findings_NameNewAndNoLongerDetectedAntibodies()
    {
        var f = InvestigationComparison.Findings(new[]
        {
            Snap("A", "2026-03-01", new[] { "anti-Jka" }),
            Snap("B", "2026-09-01", new[] { "anti-K" }),
        });
        Assert.Contains(f, x => x.Kind == ComparisonFindingKind.NewAntibody && x.Text.Contains("anti-K"));
        Assert.Contains(f, x => x.Kind == ComparisonFindingKind.NoLongerDetected && x.Text.Contains("anti-Jka") && x.Text.Contains("fall below detection"));
    }

    [Fact]
    public void Findings_UseSuspectedAntibodies_WhenNothingIsConfirmed()
    {
        var f = InvestigationComparison.Findings(new[]
        {
            Snap("A", "2026-03-01", new[] { "anti-E" }),
            Snap("B", "2026-09-01", suspected: new[] { ("anti-E", 0.9), ("anti-c", 0.6) }),
        });
        var n = Assert.Single(f);
        Assert.Equal(ComparisonFindingKind.NewAntibody, n.Kind);
        Assert.Contains("anti-c", n.Text);
    }

    [Fact]
    public void Findings_FlagAPhenotypeChange_AsPossibleWrongBloodInTube()
    {
        var f = InvestigationComparison.Findings(new[]
        {
            Snap("A", "2026-03-01", phenotype: "K+ E-"),
            Snap("B", "2026-09-01", phenotype: "K- E-"),
        });
        var p = Assert.Single(f);
        Assert.Equal(ComparisonFindingKind.PhenotypeChange, p.Kind);
        Assert.Contains("K+ on A", p.Text);
        Assert.Contains("wrong blood in tube", p.Text);
        Assert.Empty(InvestigationComparison.PhenotypeDifferences("K+", "k+"));   // antigen case: K and k are different antigens
    }

    [Fact]
    public void Findings_FlagADatChange()
    {
        var f = InvestigationComparison.Findings(new[]
        {
            Snap("A", "2026-03-01", dat: "Negative"),
            Snap("B", "2026-09-01", dat: "Positive (IgG 2+)"),
        });
        Assert.Equal(ComparisonFindingKind.DatChange, Assert.Single(f).Kind);
    }

    [Fact]
    public void ForAccessions_ReadsThePatientsInvestigationsFromTheDatabase()
    {
        using var iso = new IsolatedDatabase();
        foreach (var (acc, date) in new[] { ("CMP-1", "2026-03-01"), ("CMP-2", "2026-09-01") })
        {
            iso.Db.AddSpecimen(acc, "serum", null, createdDate: date, phenotype: acc == "CMP-1" ? "E+" : "E-");
            iso.Db.UpdateSpecimenMrn(acc, "MRN-CMP");
            var panel = iso.Db.AddPanel("P", "L-" + acc, "V", 2, null, false);
            iso.Db.LinkSpecimenPanel(acc, panel);
            iso.Db.SaveReaction(acc, panel, "1", "0", "0", "0", "2+");
            iso.Db.SaveReaction(acc, panel, "AC", "0", "0", "0", "0");
        }
        iso.Db.SetSpecimenFinalCall("CMP-2", "anti-K", null, "DP");

        var r = InvestigationComparison.ForAccessions(iso.Db, new[] { "CMP-2", "CMP-1" }, CriticalTiterTable.Empty);
        Assert.Equal(new[] { "CMP-1", "CMP-2" }, r.Columns.Select(c => c.Accession));
        Assert.Equal("negative", r.Columns[0].Autocontrol);
        Assert.Contains("lot L-CMP-1", r.Columns[0].Panels.Single());
        Assert.Contains(r.Findings, f => f.Kind == ComparisonFindingKind.NewAntibody && f.Text.Contains("anti-K"));
        Assert.Contains(r.Findings, f => f.Kind == ComparisonFindingKind.PhenotypeChange && f.Text.Contains("E+ on CMP-1"));
    }
}

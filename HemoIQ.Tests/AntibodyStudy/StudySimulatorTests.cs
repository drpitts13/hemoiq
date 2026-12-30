using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.Validation.Study;

namespace HemoIQ.Tests.AntibodyStudy;

/// <summary>
/// Round 3 #30: the study simulator's opt-in realism (additive strength, reading errors, enhanced
/// methods, rouleaux, phenotyped adsorption, RhIG) and the scoring update (suspected despite rule-out,
/// masked antibodies, negative controls, alternative patterns).
/// </summary>
public class StudySimulatorTests
{
    private static StudyScenario Case(string panels, params StudyAb[] abs) =>
        new("T-" + Guid.NewGuid().ToString("N")[..6], "test", "test",
            abs.Where(a => !a.IsPanSpecific).Select(a => a.Name).ToArray(), abs, panels.Split(','));

    private static Dictionary<string, string> Cell(string panel, int number) =>
        StudyPanels.Antigens(StudyPanels.Find(panel).Cells[number - 1]);

    private static StudyAb G(string ag, string homo, string? het = null) => new(ag, AbClass.IgG, homo, het);

    [Fact]
    public void Additive_TwoReactingAntibodies_ReadOneGradeAboveTheStronger()
    {
        // Panel A cell 3 is R2R2: c+ (homozygous) and E+ (homozygous).
        var plain = Case("A", G("c", "2+", "1+"), G("E", "2+", "1+"));
        var run = AntibodyStudyRunner.StudyRun.Parse("A");
        Assert.Equal("2+", AntibodyStudyRunner.Read(plain, "3", Cell("A", 3), run).AHG);
        Assert.Equal("3+", AntibodyStudyRunner.Read(plain with { Additive = true }, "3", Cell("A", 3), run).AHG);
        // A cell with one antibody is unchanged (cell 6, rr: c+ E-).
        Assert.Equal("2+", AntibodyStudyRunner.Read(plain with { Additive = true }, "6", Cell("A", 6), run).AHG);
        // Capped at 4+.
        var strong = Case("A", G("c", "4+"), G("E", "4+")) with { Additive = true };
        Assert.Equal("4+", AntibodyStudyRunner.Read(strong, "3", Cell("A", 3), run).AHG);
    }

    [Fact]
    public void DefaultScenario_ReadsAsTheOldSimulator()
    {
        var s = Case("A", G("Jka", "2+", "1+"), new StudyAb("M", AbClass.IgM, "2+", "w+"));
        var run = AntibodyStudyRunner.StudyRun.Parse("A");
        for (int i = 1; i <= 11; i++)
        {
            var read = AntibodyStudyRunner.Read(s, i.ToString(), Cell("A", i), run);
            var old = AntibodyStudyRunner.React(i.ToString(), Cell("A", i), s.Antibodies, run);
            Assert.Equal(old, (read.IS, read.C37, read.AHG, read.CC));
            Assert.Null(read.Extra);
        }
    }

    [Fact]
    public void Artifacts_ReplaceTheCellsReading()
    {
        var s = Case("A", G("Jka", "2+", "1+")) with
        {
            Artifacts = new[]
            {
                new StudyArtifact("A", "1", StudyArtifactKind.FalseNegative),
                new StudyArtifact("A", "4", StudyArtifactKind.FailedCheckCell),
                new StudyArtifact("A", "2", StudyArtifactKind.FalsePositive, "1+"),
            },
        };
        var run = AntibodyStudyRunner.StudyRun.Parse("A");
        var fn = AntibodyStudyRunner.Read(s, "1", Cell("A", 1), run);
        Assert.Equal(("0", "2+"), (fn.AHG, fn.CC));
        var cc = AntibodyStudyRunner.Read(s, "4", Cell("A", 4), run);
        Assert.Equal(("0", "0"), (cc.AHG, cc.CC));
        var fp = AntibodyStudyRunner.Read(s, "2", Cell("A", 2), run); // Jk(a-b+): no antibody
        Assert.Equal(("1+", "NT"), (fp.AHG, fp.CC));
        // Another run of the same panel is not affected (ficin enhances Jka: 2+ becomes 3+).
        Assert.Equal("3+", AntibodyStudyRunner.Read(s, "1", Cell("A", 1), AntibodyStudyRunner.StudyRun.Parse("A:Ficin")).AHG);
    }

    [Fact]
    public void EnhancedOnlyAntibody_ReactsInPegAndNotInTube()
    {
        var s = Case("A,B", new StudyAb("E", AbClass.IgG, "2+", "1+", EnhancedOnly: true), G("K", "3+"));
        var peg = AntibodyStudyRunner.StudyRun.Parse("A@PEG");
        Assert.Equal("PEG", peg.Method);
        var e = AntibodyStudyRunner.Read(s, "3", Cell("A", 3), peg); // R2R2: E+ K-
        Assert.Equal("0", e.AHG);
        Assert.Equal("2+", e.Extra!["PEG"]);
        Assert.Equal("2+", e.CC);
        var k = AntibodyStudyRunner.Read(s, "2", Cell("A", 2), peg); // K+ E-: tube and PEG both
        Assert.Equal(("3+", "3+"), (k.AHG, k.Extra!["PEG"]));
        var tube = AntibodyStudyRunner.Read(s, "3", Cell("B", 3), AntibodyStudyRunner.StudyRun.Parse("B")); // R2R2 K+
        Assert.Equal("3+", tube.AHG); // anti-K only
        Assert.Null(tube.Extra);
        var parsed = AntibodyStudyRunner.StudyRun.Parse("D@Gel:DTT");
        Assert.Equal(("D", "Gel", CellTreatment.DTT), (parsed.PanelKey, parsed.Method, parsed.Cell));
    }

    [Fact]
    public void Rouleaux_ReactsBeforeAhgOnEveryCellAndTheAutocontrol()
    {
        var s = Case("A", new StudyAb(StudyAb.Rouleaux, AbClass.IgM, "2+"));
        var run = AntibodyStudyRunner.StudyRun.Parse("A");
        var cell = AntibodyStudyRunner.Read(s, "5", Cell("A", 5), run);
        var ac = AntibodyStudyRunner.Read(s, "AC", null, run);
        Assert.Equal(("2+", "2+", "0", "2+"), (cell.IS, cell.C37, cell.AHG, cell.CC));
        Assert.Equal(("2+", "2+", "0"), (ac.IS, ac.C37, ac.AHG));
        Assert.Empty(s.Expected);
    }

    [Fact]
    public void AlloAdsorption_RemovesTheAutoantibodyAndAntibodiesToAdsorbingCellAntigens()
    {
        var s = Case("A", new StudyAb(StudyAb.WarmAuto, AbClass.IgG, "2+"), G("Jka", "2+", "1+"), G("D", "3+")) with
        { AdsorbingPhenotype = "R1R1 K- Jk(a-b+)" };
        var adsorbed = AntibodyStudyRunner.StudyRun.Parse("A:AlloAdsorb");
        Assert.Equal(SerumTreatment.AlloAdsorption, adsorbed.Serum);
        // Cell 9 is R0V r, Jk(a+b-): D removed by the R1R1 cells, Jka (absent from them) remains.
        Assert.Equal("2+", AntibodyStudyRunner.Read(s, "9", Cell("A", 9), adsorbed).AHG);
        // Cell 2 (R1R1, Jk(a-b+)) carries only removed antigens: nonreactive, and so is the autocontrol.
        Assert.Equal("0", AntibodyStudyRunner.Read(s, "2", Cell("A", 2), adsorbed).AHG);
        Assert.Equal("0", AntibodyStudyRunner.Read(s, "AC", null, adsorbed).AHG);
        Assert.Equal("3+", AntibodyStudyRunner.Read(s, "2", Cell("A", 2), AntibodyStudyRunner.StudyRun.Parse("A")).AHG);
    }

    [Fact]
    public void BuildDatabase_RecordsRhigExtraPhasesAdsorbingCellsAndTheExpiredLot()
    {
        using var iso = new IsolatedDatabase();
        var s = Case("AX,A@PEG,A:AlloAdsorb", new StudyAb("E", AbClass.IgG, "2+", "1+", EnhancedOnly: true)) with
        { RhigDaysAgo = 10, AdsorbingPhenotype = "R1R1 K-" };
        var build = AntibodyStudyRunner.BuildDatabase(iso.Db, new[] { s });
        var sid = AntibodyStudyRunner.SpecimenId(s);
        Assert.Equal(DateTime.Today.AddDays(-10).ToString("yyyy-MM-dd"), iso.Db.GetSpecimen(sid)!.RhigDate);
        var expired = iso.Db.GetPanel(build.PanelIds["AX"])!;
        Assert.True(string.Compare(expired.ExpirationDate, DateTime.Today.ToString("yyyy-MM-dd"), StringComparison.Ordinal) < 0);
        var runs = iso.Db.GetAllSpecimenRuns(sid);
        Assert.Equal("R1R1 K-", runs.Single(r => r.SerumTreatment == SerumTreatment.AlloAdsorption).AdsorbingPhenotype);
        var pegRun = build.RunIds[(sid, "A@PEG")];
        var cell3 = iso.Db.GetAllSpecimenReactions(sid).Single(r => r.RunId == pegRun && r.CellNumber == "3");
        Assert.Equal("2+", cell3.ExtraPhases["PEG"]);
        // A scenario set without the expired lot does not create it.
        using var plain = new IsolatedDatabase();
        Assert.False(AntibodyStudyRunner.BuildDatabase(plain.Db, new[] { Case("A", G("K", "3+")) }).PanelIds.ContainsKey("AX"));
    }

    // ── Scoring ──────────────────────────────────────────────────────────

    private static AnalysisResult Result(params (string Ab, bool MeetsRule)[] suspected)
    {
        var r = new AnalysisResult { SettingsUsed = new LabSettings() };
        foreach (var (ab, meets) in suspected)
        {
            r.Suspected[ab] = 0.9;
            r.SuspectedStatistics[ab] = new SuspectedStatistics { CombinedScore = 0.9, MeetsIdentificationRule = meets };
        }
        return r;
    }

    [Fact]
    public void ReconsideredRuleoutOfAPresentAntibody_IsPartialNotMiss()
    {
        var s = Case("A", G("Jka", "2+", "1+"));
        var r = Result(("anti-Jka", false));
        r.RuledOut["anti-Jka"] = 1;
        r.ReconsideredRuleouts.Add(new ReconsideredRuleout { Antibody = "anti-Jka", Antigen = "Jka" });
        var o = AntibodyStudyRunner.Score(s, r);
        Assert.Equal(StudyVerdict.Partial, o.Verdict);
        Assert.Contains("anti-Jka", o.SuspectedDespiteRuleout);
        Assert.Empty(o.FalselyRuledOut);

        // Even if it met the rule, a ruled-out antibody stays Partial until the rule-out cell is retested.
        var met = Result(("anti-Jka", true));
        met.RuledOut["anti-Jka"] = 1;
        met.ReconsideredRuleouts.Add(new ReconsideredRuleout { Antibody = "anti-Jka" });
        Assert.Equal(StudyVerdict.Partial, AntibodyStudyRunner.Score(s, met).Verdict);

        // Ruled out and not reconsidered: still a miss.
        var plain = Result();
        plain.RuledOut["anti-Jka"] = 1;
        Assert.Equal(StudyVerdict.Miss, AntibodyStudyRunner.Score(s, plain).Verdict);
    }

    [Fact]
    public void MaskedExpectedAntibody_IsPartial()
    {
        var s = Case("A", G("c", "2+", "1+"), G("E", "2+", "1+"));
        var r = Result(("anti-c", true));
        r.AntibodySolution = new AntibodySetSolution { Antibodies = { "anti-c" }, Masked = { ["anti-E"] = "strength" } };
        var o = AntibodyStudyRunner.Score(s, r);
        Assert.Equal(StudyVerdict.Partial, o.Verdict);
        Assert.Contains("anti-E", o.MaskedFound);
        r.AntibodySolution.Masked.Clear();
        Assert.Equal(StudyVerdict.Miss, AntibodyStudyRunner.Score(s, r).Verdict);
    }

    [Fact]
    public void NegativeControlViolation_MakesTheCaseAtBestPartial()
    {
        var s = Case("A", G("c", "3+", "2+")) with { Absent = new[] { "anti-E" } };
        var r = Result(("anti-c", true));
        Assert.Equal(StudyVerdict.Correct, AntibodyStudyRunner.Score(s, r).Verdict);
        r.AntibodySolution = new AntibodySetSolution { Antibodies = { "anti-c" }, Masked = { ["anti-E"] = "strength" } };
        var o = AntibodyStudyRunner.Score(s, r);
        Assert.Equal(StudyVerdict.Partial, o.Verdict);
        Assert.Contains("anti-E listed as masked", o.ControlViolations);
        var counters = AntibodyStudyRunner.Round3Counters(new[] { o });
        Assert.Contains("violations: **1**", counters);
        Assert.Contains("1 of an absent one", counters);
    }

    [Fact]
    public void ExpectedPattern_AcceptsAlternatives_AndPassiveAntiDIsReadAsAPattern()
    {
        var dara = Case("A", new StudyAb(StudyAb.Dara, AbClass.IgG, "2+")) with { ExpectedPattern = "AntiCD38|DttDestroyed" };
        var r = Result();
        r.ReactionPatterns.Add(new ReactionPatternNote { Kind = "AntiCD38" });
        Assert.Equal(StudyVerdict.Correct, AntibodyStudyRunner.Score(dara, r).Verdict);

        var passive = Case("A", G("D", "w+")) with { ExpectedPattern = AntibodyStudyRunner.ProbablyPassiveAntiD };
        var p = Result(("anti-D", true));
        Assert.Equal(StudyVerdict.Partial, AntibodyStudyRunner.Score(passive, p).Verdict);
        p.PassiveAntiD = new PassiveAntiDFinding { ProbablyPassive = true };
        Assert.Equal(StudyVerdict.Correct, AntibodyStudyRunner.Score(passive, p).Verdict);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Scoring_ReadsTheRuleTheAnalysisUsed_ForN(int n)
    {
        // Scoring does not apply its own N: an antibody is "identified" when the analysis says it met
        // the lab's N+N rule (1+1 or 3+3), and the verdict follows.
        using var iso = new IsolatedDatabase();
        var s = StudyScenarios.Batch10.Single(x => x.Id == "B10-17");
        AntibodyStudyRunner.BuildDatabase(iso.Db, new[] { s });
        var settings = new LabSettings { IdentificationCellCount = n };
        var r = iso.Analyzer.AnalyzeSpecimen(AntibodyStudyRunner.SpecimenId(s), updateDb: false, settings);
        Assert.Equal(n, r.SettingsUsed!.IdentificationCellCount);
        var o = AntibodyStudyRunner.Score(s, r);
        var met = r.SuspectedStatistics.TryGetValue("anti-c", out var st) && st.MeetsIdentificationRule;
        Assert.Equal(met, o.Confirmed.Contains("anti-c"));
        if (!met) Assert.NotEqual(StudyVerdict.Correct, o.Verdict);
    }

    [Fact]
    public void Batch10_HasAboutThirtyCasesWithExpectedAnswersAndNegativeControls()
    {
        var b10 = StudyScenarios.Batch10;
        Assert.InRange(b10.Length, 28, 40);
        Assert.Equal(b10.Length, b10.Select(x => x.Id).Distinct().Count());
        Assert.All(b10, x => Assert.StartsWith("B10-", x.Id));
        Assert.All(b10, x => Assert.True(x.Expected.Length > 0 || x.ExpectedPattern != null || x.Absent != null, x.Id));
        Assert.Contains(b10, x => x.Absent is { Length: > 0 });
        Assert.Contains(b10, x => x.Artifacts?.Any(a => a.Kind == StudyArtifactKind.FailedCheckCell) == true);
        Assert.Contains(b10, x => x.Panels.Any(t => t.Contains('@')));
        Assert.Contains(b10, x => x.Panels.Any(t => t.StartsWith("AX", StringComparison.Ordinal)));
        Assert.Contains(b10, x => x.Additive);
        Assert.Contains(b10, x => x.RhigDaysAgo != null);
        Assert.Contains(b10, x => x.AdsorbingPhenotype != null);
        Assert.Contains(b10, x => x.Antibodies.Any(a => a.Antigen == StudyAb.Rouleaux));
        // Planted reading errors (the release self-test tolerates false rule-outs only on these).
        Assert.All(new[] { "B10-01", "B10-02", "B10-03", "B10-04", "B10-05", "B10-06", "B10-11", "B10-32" },
            id => Assert.True(b10.Single(x => x.Id == id).HasPlantedReadingError, id));
        Assert.False(b10.Single(x => x.Id == "B10-17").HasPlantedReadingError);
        Assert.DoesNotContain(StudyScenarios.All, x => !x.Id.StartsWith("B10-", StringComparison.Ordinal) && x.HasPlantedReadingError);
        // The opt-ins are not used by the earlier batches, so their reactions are unchanged.
        Assert.All(StudyScenarios.All.Where(x => !x.Id.StartsWith("B10-", StringComparison.Ordinal)), x =>
            Assert.True(!x.Additive && x.Artifacts == null && x.RhigDaysAgo == null && x.AdsorbingPhenotype == null
                        && x.Panels.All(t => !t.Contains('@') && !t.StartsWith("AX", StringComparison.Ordinal))
                        && x.Antibodies.All(a => !a.EnhancedOnly && a.Antigen != StudyAb.Rouleaux), x.Id));
    }
}

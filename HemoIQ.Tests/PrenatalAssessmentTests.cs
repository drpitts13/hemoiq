using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

[Collection("PersistentDatabase")]
public class PrenatalAssessmentTests
{
    private static readonly DateTime Today = new(2026, 11, 20);

    private static Specimen S(string? final = null) => new()
    {
        AccessionNumber = "PN-1", CreatedDate = "2026-11-10", CollectedAt = "2026-11-10 08:00",
        PregnancyStatus = PregnancyStatus.Pregnant, FinalAntibodies = final,
    };

    private static TiterHistoryEntry Titer(string ab, int titer, int? critical) => new()
    {
        Antibody = ab, Accession = "PN-1", CollectionDate = "2026-11-10", TestedOn = "2026-11-11",
        Method = "Tube IAT (saline)", Titer = titer, CriticalTiter = critical,
    };

    private static List<string> Build(PrenatalRecord record, Specimen s, IReadOnlyList<PrenatalAssessment.AssessedAntibody> abs,
        IReadOnlyList<TiterHistoryEntry>? titers = null) =>
        PrenatalAssessment.Build(new PrenatalAssessment.Inputs
        {
            Specimen = s, Record = record, Antibodies = abs, Titers = titers ?? Array.Empty<TiterHistoryEntry>(),
            RhigPassiveWindowDays = 84, FollowUpBelowCritical = "BELOW-NOTE", FollowUpAtCritical = "AT-NOTE", Today = Today,
        });

    [Fact]
    public void HdfnTable_CitesItsSource_AndKnowsTheSevereAntibodies()
    {
        Assert.Equal(HdfnRisk.Severe, HdfnRiskTable.For("anti-D")!.Risk);
        Assert.Equal(HdfnRisk.Severe, HdfnRiskTable.For("anti-K")!.Risk);
        Assert.Equal(HdfnRisk.Severe, HdfnRiskTable.For("anti-c")!.Risk);
        Assert.NotEqual(HdfnRisk.Severe, HdfnRiskTable.For("anti-k")!.Risk);   // antigen case matters
        Assert.Equal(HdfnRisk.NotAssociated, HdfnRiskTable.For("anti-Lea")!.Risk);
        Assert.Contains("AABB Technical Manual", HdfnRiskTable.Source);
    }

    [Fact]
    public void FetalAntigenProbability_FollowsThePartnersZygosity()
    {
        var partner = new[]
        {
            new PartnerAntigen { Antigen = "K", Status = PartnerAntigenStatus.Positive, Zygosity = PartnerZygosity.Heterozygous },
            new PartnerAntigen { Antigen = "D", Status = PartnerAntigenStatus.Positive, Zygosity = PartnerZygosity.Homozygous },
            new PartnerAntigen { Antigen = "E", Status = PartnerAntigenStatus.Negative },
            new PartnerAntigen { Antigen = "c", Status = PartnerAntigenStatus.Positive, Zygosity = PartnerZygosity.Unknown },
        };
        Assert.Equal((50, 50), Pct(PrenatalAssessment.FetalAntigenProbability("K", partner)));
        Assert.Equal((100, 100), Pct(PrenatalAssessment.FetalAntigenProbability("D", partner)));
        Assert.Equal((0, 0), Pct(PrenatalAssessment.FetalAntigenProbability("E", partner)));
        Assert.Equal((50, 100), Pct(PrenatalAssessment.FetalAntigenProbability("c", partner)));
        Assert.Equal(((int?)null, (int?)null), Pct(PrenatalAssessment.FetalAntigenProbability("k", partner)));
    }

    private static (int?, int?) Pct((string Text, int? Min, int? Max) p) => (p.Min, p.Max);

    [Fact]
    public void GestationalAge_FromWeeksOrFromTheEdd()
    {
        var collected = new DateTime(2026, 11, 10);
        var byWeeks = new PrenatalRecord { GestationalWeeks = 24, GestationalDays = 3 };
        Assert.Equal(new GestationalAge(24, 3), PrenatalAssessment.GestationalAgeOn(byWeeks, collected, collected));
        Assert.Equal(new GestationalAge(25, 6), PrenatalAssessment.GestationalAgeOn(byWeeks, collected, collected.AddDays(10)));
        var byEdd = new PrenatalRecord { EstimatedDeliveryDate = "2027-02-16" };   // 98 days ahead → 182 days = 26w0d
        Assert.Equal(new GestationalAge(26, 0), PrenatalAssessment.GestationalAgeOn(byEdd, collected, collected));
        Assert.Null(PrenatalAssessment.GestationalAgeOn(new PrenatalRecord(), collected, collected));
    }

    [Fact]
    public void Assessment_ComparesTheTiterWithTheCriticalTiter_AndPicksTheFollowUpNote()
    {
        var record = new PrenatalRecord
        {
            SpecimenId = "PN-1", GestationalWeeks = 20,
            PartnerAntigens = { new PartnerAntigen { Antigen = "K", Status = PartnerAntigenStatus.Positive, Zygosity = PartnerZygosity.Heterozygous } },
        };
        var abs = new[] { new PrenatalAssessment.AssessedAntibody("anti-K", "confirmed on this specimen") };

        var below = Build(record, S("anti-K"), abs, new[] { Titer("anti-K", 4, 8) });
        Assert.Equal(PrenatalAssessment.Heading, below[0]);
        Assert.Contains(below, l => l.Contains("Gestational age at collection: 20w0d"));
        Assert.Contains(below, l => l.StartsWith("anti-K (confirmed on this specimen): severe HDFN reported", StringComparison.Ordinal));
        Assert.Contains(below, l => l.Contains("probability 50%"));
        Assert.Contains(below, l => l.Contains("below the lab's critical titer of 8"));
        Assert.Contains(below, l => l.Contains("BELOW-NOTE"));
        Assert.Contains(below, l => l.Contains("AABB Technical Manual"));

        var at = Build(record, S("anti-K"), abs, new[] { Titer("anti-K", 16, 8) });
        Assert.Contains(at, l => l.Contains("AT OR ABOVE the lab's critical titer of 8"));
        Assert.Contains(at, l => l.Contains("AT-NOTE"));
        Assert.DoesNotContain(at, l => l.Contains("BELOW-NOTE"));
    }

    [Fact]
    public void PassiveAntiD_IsSuggestedOnlyWithinTheRhigWindow()
    {
        var abs = new[] { new PrenatalAssessment.AssessedAntibody("anti-D", "confirmed on this specimen") };
        var inWindow = new PrenatalRecord { RhigGiven = RhigGiven.Yes, RhigDate = "2026-10-01" };
        Assert.Contains(Build(inWindow, S("anti-D"), abs, new[] { Titer("anti-D", 2, 16) }),
            l => l.StartsWith("POSSIBLE PASSIVE ANTI-D: RhIG given 2026-10-01, 40 day(s)", StringComparison.Ordinal) && l.Contains("low (1:2)"));

        var outside = new PrenatalRecord { RhigGiven = RhigGiven.Yes, RhigDate = "2026-01-01" };
        Assert.DoesNotContain(Build(outside, S("anti-D"), abs), l => l.Contains("PASSIVE"));

        var otherAntibody = new[] { new PrenatalAssessment.AssessedAntibody("anti-E", "confirmed on this specimen") };
        Assert.DoesNotContain(Build(inWindow, S("anti-E"), otherAntibody), l => l.Contains("PASSIVE"));
    }

    [Fact]
    public void AntibodiesFor_UsesConfirmedElseSuspected_PlusPriorAndTitered()
    {
        var prior = new[] { new PriorConfirmedAntibody { Antibody = "anti-Jka", Accession = "OLD", Date = "2025-01-01" } };
        var open = PrenatalAssessment.AntibodiesFor(S(), new[] { "anti-E" }, prior, new[] { Titer("anti-D", 8, 16) });
        Assert.Equal(new[] { "anti-E", "anti-D", "anti-Jka" }, open.Select(a => a.Antibody));
        Assert.Contains("not confirmed", open[0].Basis);
        var confirmed = PrenatalAssessment.AntibodiesFor(S("anti-K"), new[] { "anti-E" }, prior, Array.Empty<TiterHistoryEntry>());
        Assert.Equal(new[] { "anti-K", "anti-Jka" }, confirmed.Select(a => a.Antibody));
    }

    [Fact]
    public void Validate_RefusesInconsistentEntries()
    {
        Assert.Throws<ArgumentException>(() => PrenatalAssessment.Validate(new PrenatalRecord { GestationalWeeks = 45 }, Today));
        Assert.Throws<ArgumentException>(() => PrenatalAssessment.Validate(new PrenatalRecord { GestationalDays = 3 }, Today));
        Assert.Throws<ArgumentException>(() => PrenatalAssessment.Validate(new PrenatalRecord { RhigGiven = RhigGiven.No, RhigDate = "2026-10-01" }, Today));
        Assert.Throws<ArgumentException>(() => PrenatalAssessment.Validate(new PrenatalRecord { RhigDate = "2026-12-01" }, Today));
        Assert.Throws<ArgumentException>(() => PrenatalAssessment.Validate(new PrenatalRecord
        {
            PartnerAntigens = { new PartnerAntigen { Antigen = "K" }, new PartnerAntigen { Antigen = "K" } },
        }, Today));
        var ok = PrenatalAssessment.Validate(new PrenatalRecord { GestationalWeeks = 30, RhigDate = "2026-10-01" }, Today);
        Assert.Equal(0, ok.GestationalDays);
        Assert.Equal(RhigGiven.Yes, ok.RhigGiven);
    }

    [Fact]
    public void PrenatalRecord_IsStoredAudited_AndAppearsInTheClinicalReport()
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("PN-DB", "serum", null, createdDate: "2026-11-10");
        var record = new PrenatalRecord
        {
            SpecimenId = "PN-DB", GestationalWeeks = 28, GestationalDays = 2, RhigGiven = RhigGiven.No,
            PartnerAntigens = { new PartnerAntigen { Antigen = "D", Status = PartnerAntigenStatus.Positive, Zygosity = PartnerZygosity.Heterozygous } },
            Notes = "Referred by OB",
        };
        iso.Db.SavePrenatalRecord(record);
        var stored = iso.Db.GetPrenatalRecord("PN-DB")!;
        Assert.Equal(28, stored.GestationalWeeks);
        Assert.Equal("heterozygous", stored.PartnerAntigens.Single().Zygosity);
        Assert.Single(iso.Db.GetAuditEventsByAction("add_prenatal"));

        iso.Db.SavePrenatalRecord(record);   // unchanged: no new audit event
        Assert.Empty(iso.Db.GetAuditEventsByAction("update_prenatal"));
        record.GestationalWeeks = 29;
        iso.Db.SavePrenatalRecord(record);
        var update = Assert.Single(iso.Db.GetAuditEventsByAction("update_prenatal"));
        Assert.Contains("28", update.BeforeJson);
        Assert.Contains("29", update.AfterJson);

        iso.Db.SetSpecimenFinalCall("PN-DB", "anti-D", null, "DP");
        var text = iso.Reports.GeneratePreviewText(ReportType.ClinicalIdentification, "PN-DB");
        Assert.Contains(PrenatalAssessment.Heading, text);
        Assert.Contains("anti-D (confirmed on this specimen): severe HDFN reported", text);

        iso.Db.AddSpecimen("PN-X", "serum", null);
        iso.Db.CancelInvestigation("PN-X", "Wrong patient");
        Assert.Throws<RecordLockedException>(() => iso.Db.SavePrenatalRecord(new PrenatalRecord { SpecimenId = "PN-X" }));
    }
}

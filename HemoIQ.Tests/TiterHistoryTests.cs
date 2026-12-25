using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

[Collection("PersistentDatabase")]
public class TiterHistoryTests
{
    private static readonly DateTime Today = new(2026, 11, 20);

    private static Specimen S(string acc, string collected) => new() { AccessionNumber = acc, CreatedDate = collected, Mrn = "M1" };

    private static TiterResult T(string acc, string ab, int titer, string method = "Tube IAT (saline)", string tested = "2026-11-01") =>
        new() { SpecimenId = acc, Antibody = ab, Titer = titer, Method = method, TestedOn = tested };

    [Fact]
    public void Assemble_SortsByAntibodyThenCollectionDate_AcrossSpecimens()
    {
        var specimens = new[] { S("B", "2026-09-01"), S("A", "2026-07-01"), S("C", "2026-11-01") };
        var recorded = new[] { T("C", "anti-D", 64), T("A", "anti-D", 8), T("B", "anti-D", 16), T("A", "anti-K", 4), T("X", "anti-D", 512) };

        var h = TiterHistory.Assemble(specimens, recorded, Array.Empty<TiterHistoryEntry>(), CriticalTiterTable.Empty);

        Assert.Equal(new[] { "anti-D", "anti-D", "anti-D", "anti-K" }, h.Select(e => e.Antibody));
        Assert.Equal(new[] { "A", "B", "C" }, h.Where(e => e.Antibody == "anti-D").Select(e => e.Accession));
        Assert.Equal("2026-07-01", h[0].CollectionDate);
        Assert.DoesNotContain(h, e => e.Accession == "X");
    }

    [Fact]
    public void FourfoldRise_IsTwoOrMoreDilutions_FromThePreviousSpecimen()
    {
        var specimens = new[] { S("A", "2026-07-01"), S("B", "2026-09-01"), S("C", "2026-11-01") };
        var h = TiterHistory.Assemble(specimens, new[] { T("A", "anti-D", 8), T("B", "anti-D", 16), T("C", "anti-D", 64) },
            Array.Empty<TiterHistoryEntry>(), CriticalTiterTable.Empty);

        Assert.Null(h[0].Previous);
        Assert.False(h[1].FourfoldRise);              // 8 → 16: one dilution
        Assert.Equal(1, h[1].DilutionStepsChange);
        Assert.True(h[2].FourfoldRise);               // 16 → 64: two dilutions
        Assert.Equal("B", h[2].Previous!.Accession);
        Assert.Contains("FOURFOLD RISE from 1:16 (B, 2026-09-01)", h[2].Flag);
        Assert.Equal(2, TiterHistory.DilutionSteps(16, 64));
        Assert.Equal(-3, TiterHistory.DilutionSteps(64, 8));
    }

    [Fact]
    public void DifferentMethods_AreNeverCompared()
    {
        var specimens = new[] { S("A", "2026-07-01"), S("B", "2026-09-01") };
        var h = TiterHistory.Assemble(specimens,
            new[] { T("A", "anti-D", 4, "Tube IAT (saline)"), T("B", "anti-D", 64, "Gel IAT") },
            Array.Empty<TiterHistoryEntry>(), CriticalTiterTable.Empty);
        Assert.All(h, e => Assert.False(e.FourfoldRise));
        Assert.All(h, e => Assert.Null(e.Previous));

        // The same method in a different letter case is the same method.
        var same = TiterHistory.Assemble(specimens,
            new[] { T("A", "anti-D", 4, "Gel IAT"), T("B", "anti-D", 64, "gel iat") },
            Array.Empty<TiterHistoryEntry>(), CriticalTiterTable.Empty);
        Assert.True(same[1].FourfoldRise);
    }

    [Fact]
    public void AntigenCase_SeparatesAntiKFromAntik()
    {
        var specimens = new[] { S("A", "2026-07-01"), S("B", "2026-09-01") };
        var h = TiterHistory.Assemble(specimens, new[] { T("A", "anti-K", 2), T("B", "anti-k", 64) },
            Array.Empty<TiterHistoryEntry>(), CriticalTiterTable.From(CriticalTiterTable.Default));
        Assert.All(h, e => Assert.False(e.FourfoldRise));
        Assert.Null(h.Single(e => e.Antibody == "anti-k").CriticalTiter);
        Assert.Equal(8, h.Single(e => e.Antibody == "anti-K").CriticalTiter);
    }

    [Fact]
    public void CriticalTiterTable_ParsesDefaultsAndRejectsBadEntries()
    {
        var t = CriticalTiterTable.From(CriticalTiterTable.Default);
        Assert.Equal(16, t.For("anti-D"));
        Assert.Equal(8, t.For("anti-K"));
        Assert.Null(t.For("anti-E"));
        Assert.True(CriticalTiterTable.TryParse("anti-D: 1:32; anti-c=16", out var parsed, out _));
        Assert.Equal(32, parsed.For("anti-D"));
        Assert.Equal("anti-D=32; anti-c=16", parsed.Format());
        Assert.True(CriticalTiterTable.TryParse("", out var empty, out _));
        Assert.Empty(empty.Values);
        Assert.False(CriticalTiterTable.TryParse("anti-D=12", out _, out var p1));
        Assert.NotNull(p1);
        Assert.False(CriticalTiterTable.TryParse("anti-D=16; anti-D=32", out _, out _));
        Assert.False(CriticalTiterTable.TryParse("anti-Zz=16", out _, out _));
    }

    [Fact]
    public void Validate_RefusesBadTiters()
    {
        Assert.Throws<ArgumentException>(() => TiterHistory.Validate(T("A", "anti-D", 12), Today));
        Assert.Throws<ArgumentException>(() => TiterHistory.Validate(T("A", "anti-Zz", 16), Today));
        Assert.Throws<ArgumentException>(() => TiterHistory.Validate(T("A", "anti-D", 16, method: " "), Today));
        Assert.Throws<ArgumentException>(() => TiterHistory.Validate(T("A", "anti-D", 16, tested: "2026-12-01"), Today));
        Assert.Throws<ArgumentException>(() => TiterHistory.Validate(new TiterResult { SpecimenId = "A", Antibody = "anti-D", Titer = 16, Method = "Gel", Score = 301 }, Today));
        var ok = TiterHistory.Validate(T("A", " anti-D ", 16, tested: ""), Today);
        Assert.Equal("anti-D", ok.Antibody);
        Assert.Equal("2026-11-20", ok.TestedOn);
    }

    [Fact]
    public void FromDilutionGrades_TakesTheLastPositiveTube_AndSumsTheScore()
    {
        var grades = new Dictionary<string, string> { ["Dil1"] = "3+", ["Dil2"] = "2+", ["Dil4"] = "1+", ["Dil8"] = "0" };
        var t = TiterHistory.FromDilutionGrades(grades);
        Assert.Equal(4, t!.Value.Titer);
        Assert.Equal(10 + 8 + 5, t.Value.Score);
        Assert.Null(TiterHistory.FromDilutionGrades(new Dictionary<string, string> { ["Dil1"] = "0" }));
    }

    [Fact]
    public void StoredTiters_BuildThePatientHistory_RaiseTheBannerAndAWorklistAlert()
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("TT-1", "serum", null, createdDate: "2026-07-01");
        iso.Db.AddSpecimen("TT-2", "serum", null, createdDate: "2026-09-01");
        iso.Db.UpdateSpecimenMrn("TT-1", "MRN-T");
        iso.Db.UpdateSpecimenMrn("TT-2", "mrn-t");
        iso.Db.AddTiterResult(T("TT-1", "anti-D", 4, tested: "2026-07-02"));
        var id = iso.Db.AddTiterResult(T("TT-2", "anti-D", 32, tested: "2026-09-02"));

        var s2 = iso.Db.GetSpecimen("TT-2")!;
        var critical = CriticalTiterTable.From(CriticalTiterTable.Default);
        var history = TiterHistory.ForPatient(iso.Db, s2, critical);
        Assert.Equal(new[] { "TT-1", "TT-2" }, history.Select(h => h.Accession));
        Assert.True(history[1].FourfoldRise);
        Assert.True(history[1].AtOrAboveCritical);
        var banner = TiterHistory.Banner(history, "TT-2");
        Assert.Contains("AT/ABOVE CRITICAL TITER (16)", banner);
        Assert.Null(TiterHistory.Banner(history, "TT-1"));

        var items = TiterHistory.WorklistItems(iso.Db, new[] { iso.Db.GetSpecimen("TT-1")!, s2 }, critical);
        var item = Assert.Single(items);
        Assert.Equal(WorklistKind.CriticalTiter, item.Kind);
        Assert.Equal("TT-2", item.AccessionNumber);
        Assert.Equal("Titer", LabSettings.WorklistCategory(item.Kind));
        Assert.Empty(TiterHistory.WorklistItems(iso.Db, new[] { s2 }, CriticalTiterTable.Empty));

        var audit = iso.Db.GetAuditEventsByAction("add_titer");
        Assert.Equal(2, audit.Count);
        Assert.Equal("TT-2", audit[1].EntityId);

        Assert.Throws<ReasonRequiredException>(() => iso.Db.DeleteTiterResult(id, " "));
        iso.Db.DeleteTiterResult(id, "Entered on the wrong specimen");
        Assert.Single(iso.Db.GetTiterResultsByMrn("MRN-T"));
        Assert.Single(iso.Db.GetAuditEventsByAction("delete_titer"));
    }

    [Fact]
    public void AddTiter_IsRefusedForCancelledSpecimenAndReadOnlyUser()
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("TT-C", "serum", null);
        iso.Db.CancelInvestigation("TT-C", "Duplicate order");
        Assert.Throws<RecordLockedException>(() => iso.Db.AddTiterResult(T("TT-C", "anti-D", 16)));
        iso.Db.AddSpecimen("TT-R", "serum", null);
        Assert.Throws<ArgumentException>(() => iso.Db.AddTiterResult(T("TT-R", "anti-D", 12)));
        Assert.Throws<ArgumentException>(() => iso.Db.AddTiterResult(T("NO-SUCH", "anti-D", 16)));
        iso.As("adm", () =>
        {
            iso.Db.SaveUser(new AppUser { Login = "adm", Initials = "AD", Role = UserRole.Administrator });
            iso.Db.SaveUser(new AppUser { Login = "view", Initials = "VW", Role = UserRole.ReadOnly });
        });
        iso.As("view", () => Assert.Throws<UnauthorizedAccessException>(() => iso.Db.AddTiterResult(T("TT-R", "anti-D", 16))));
        Assert.Empty(iso.Db.GetTiterResults("TT-R"));
    }

    [Fact]
    public void CriticalTiterSettings_ClampAndTransfer()
    {
        var s = LabSettings.CreateDefault();
        Assert.Equal(CriticalTiterTable.Default, s.CriticalTiters);
        Assert.True(s.WorklistShowTiter);
        s.CriticalTiters = "anti-D=nonsense";
        s.Clamp();
        Assert.Equal(CriticalTiterTable.Default, s.CriticalTiters);

        var exported = PreferenceTransfer.Export(new LabSettings { CriticalTiters = "anti-D=32" }, Today);
        Assert.Contains("criticalTiters", exported);
        Assert.Contains("prenatalFollowUpAtCritical", exported);
    }
}

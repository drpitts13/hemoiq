using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>Round 2 #11-20: the clinical workflow records, their evidence text, worklist items and gates.</summary>
[Collection("PersistentDatabase")]
public class ClinicalWorkupTests
{
    private static readonly string Today = DateTime.Today.ToString("yyyy-MM-dd");
    private static string DaysAgo(int d) => DateTime.Today.AddDays(-d).ToString("yyyy-MM-dd");

    /// <summary>A database with registered users: technologists "tech" and "tech2", read-only "view".</summary>
    private static IsolatedDatabase WithUsers()
    {
        var iso = new IsolatedDatabase();
        iso.As("adm", () =>
        {
            iso.Db.SaveUser(new AppUser { Login = "adm", Initials = "AD", Role = UserRole.Administrator });
            iso.Db.SaveUser(new AppUser { Login = "tech", Initials = "TE", Role = UserRole.Technologist });
            iso.Db.SaveUser(new AppUser { Login = "tech2", Initials = "T2", Role = UserRole.Technologist });
            iso.Db.SaveUser(new AppUser { Login = "view", Initials = "VW", Role = UserRole.ReadOnly });
        });
        return iso;
    }

    private static void Specimen(IsolatedDatabase iso, string acc, string? mrn = null, string? created = null)
    {
        iso.Db.AddSpecimen(acc, "serum", null, createdDate: created);
        if (mrn != null) iso.Db.UpdateSpecimenMrn(acc, mrn);
    }

    // ── Migration and schema ─────────────────────────────────────────────

    [Fact]
    public void Migration10_CreatesEveryClinicalWorkupTable()
    {
        using var iso = new IsolatedDatabase();
        Assert.Empty(iso.Db.GetRhigDoses("NOPE"));
        Assert.Null(iso.Db.GetPatientMedication("NOPE"));
        Assert.Empty(iso.Db.GetAdsorptionAliquots("NOPE"));
        Assert.Empty(iso.Db.GetSpecialProductRequirements("NOPE"));
        Assert.Empty(iso.Db.GetAllCriticalResultCalls());
        Assert.Empty(iso.Db.GetGridReviews("NOPE"));
    }

    // ── Permission and audit ─────────────────────────────────────────────

    [Fact]
    public void ReadOnlyUser_CannotRecordAnyWorkupEntry()
    {
        using var iso = WithUsers();
        iso.As("tech", () => Specimen(iso, "CW-RO", "M-RO"));
        iso.As("view", () =>
        {
            Assert.Throws<UnauthorizedAccessException>(() => iso.Db.AddRhigDose(new RhigDose { Mrn = "M-RO", DoseDate = Today }));
            Assert.Throws<UnauthorizedAccessException>(() => iso.Db.SavePatientMedication(new PatientMedication { Mrn = "M-RO", AntiCd38 = true }));
            Assert.Throws<UnauthorizedAccessException>(() => iso.Db.AddAdsorptionAliquot(new AdsorptionAliquot
                { SpecimenId = "CW-RO", Method = AdsorptionMethod.Auto, AdsorbingCells = "own" }));
            Assert.Throws<UnauthorizedAccessException>(() => iso.Db.AddSpecialProductRequirement(new SpecialProductRequirement
                { Mrn = "M-RO", Product = SpecialProduct.Irradiated }));
            Assert.Throws<UnauthorizedAccessException>(() => iso.Db.AddCriticalResultCall(new CriticalResultCall
                { SpecimenId = "CW-RO", Antibodies = "anti-K", NotifiedPerson = "Dr A" }));
            Assert.Throws<UnauthorizedAccessException>(() => iso.Db.RecordGridReview("CW-RO", Array.Empty<string>(), null));
        });
        Assert.Empty(iso.Db.GetRhigDoses("M-RO"));
        Assert.Null(iso.Db.GetPatientMedication("M-RO"));
    }

    [Fact]
    public void EveryWrite_IsAudited_AndDeletesNeedAReason()
    {
        using var iso = new IsolatedDatabase();
        Specimen(iso, "CW-AU", "M-AU");
        var dose = iso.Db.AddRhigDose(new RhigDose { Mrn = "M-AU", SpecimenId = "CW-AU", DoseDate = DaysAgo(10), DoseMicrograms = 300 });
        iso.Db.SavePatientMedication(new PatientMedication { Mrn = "M-AU", AntiCd38 = true });
        var aliquot = iso.Db.AddAdsorptionAliquot(new AdsorptionAliquot
            { SpecimenId = "CW-AU", Method = AdsorptionMethod.Allo, AdsorbingCells = "R1R1", AdsorbingAntigens = "D, C, e", Adsorptions = 2 });
        var product = iso.Db.AddSpecialProductRequirement(new SpecialProductRequirement { Mrn = "M-AU", Product = SpecialProduct.Irradiated });
        iso.Db.AddCriticalResultCall(new CriticalResultCall { SpecimenId = "CW-AU", Antibodies = "anti-K", NotifiedPerson = "Dr Lee", ReadBack = true });

        Assert.Throws<ReasonRequiredException>(() => iso.Db.DeleteRhigDose(dose, " "));
        iso.Db.DeleteRhigDose(dose, "entered on wrong patient");
        iso.Db.DeleteAdsorptionAliquot(aliquot, "duplicate");
        iso.Db.RemoveSpecialProductRequirement(product, "no longer needed");

        var actions = iso.Db.GetAuditEventsForEntity("patient", "M-AU").Select(e => e.Action)
            .Concat(iso.Db.GetAuditEventsForEntity("specimen", "CW-AU").Select(e => e.Action)).ToList();
        foreach (var a in new[] { "add_rhig_dose", "delete_rhig_dose", "update_patient_medication", "add_adsorption_aliquot",
                     "delete_adsorption_aliquot", "add_special_product", "remove_special_product", "critical_result_call" })
            Assert.Contains(a, actions);
        Assert.Empty(iso.Db.GetRhigDoses("M-AU"));
        Assert.Empty(iso.Db.GetAdsorptionAliquots("CW-AU"));
        Assert.Empty(iso.Db.GetSpecialProductRequirements("M-AU"));
    }

    [Fact]
    public void Writers_ValidateTheirInput()
    {
        using var iso = new IsolatedDatabase();
        Specimen(iso, "CW-V", "M-V");
        Assert.Throws<ArgumentException>(() => iso.Db.AddRhigDose(new RhigDose { Mrn = "", DoseDate = Today }));
        Assert.Throws<ArgumentException>(() => iso.Db.AddRhigDose(new RhigDose { Mrn = "M-V", DoseDate = "not a date" }));
        Assert.Throws<ArgumentException>(() => iso.Db.AddRhigDose(new RhigDose { Mrn = "M-V", DoseDate = DateTime.Today.AddDays(3).ToString("yyyy-MM-dd") }));
        Assert.Throws<ArgumentException>(() => iso.Db.AddAdsorptionAliquot(new AdsorptionAliquot
            { SpecimenId = "CW-V", Method = "zzap", AdsorbingCells = "own" }));
        Assert.Throws<ArgumentException>(() => iso.Db.AddAdsorptionAliquot(new AdsorptionAliquot
            { SpecimenId = "CW-V", Method = AdsorptionMethod.Allo, AdsorbingCells = "R2R2", AdsorbingAntigens = "Kell!" }));
        Assert.Throws<ArgumentException>(() => iso.Db.AddAdsorptionAliquot(new AdsorptionAliquot
            { SpecimenId = "CW-V", Method = AdsorptionMethod.Allo, AdsorbingCells = "R2R2", Adsorptions = 9 }));
        Assert.Throws<ArgumentException>(() => iso.Db.AddSpecialProductRequirement(new SpecialProductRequirement { Mrn = "M-V", Product = "gold-plated" }));
        Assert.Throws<ArgumentException>(() => iso.Db.AddSpecialProductRequirement(new SpecialProductRequirement { Mrn = "M-V", Product = SpecialProduct.Other }));
        iso.Db.AddSpecialProductRequirement(new SpecialProductRequirement { Mrn = "M-V", Product = SpecialProduct.Washed });
        Assert.Throws<InvalidOperationException>(() => iso.Db.AddSpecialProductRequirement(new SpecialProductRequirement { Mrn = "M-V", Product = SpecialProduct.Washed }));
        Assert.Throws<ArgumentException>(() => iso.Db.AddCriticalResultCall(new CriticalResultCall { SpecimenId = "CW-V", Antibodies = "anti-K", NotifiedPerson = "" }));
        Assert.Throws<ArgumentException>(() => iso.Db.AddCriticalResultCall(new CriticalResultCall { SpecimenId = "CW-V", Antibodies = "", NotifiedPerson = "Dr A" }));
        Assert.Throws<ArgumentException>(() => iso.Db.AddCriticalResultCall(new CriticalResultCall
            { SpecimenId = "CW-V", Antibodies = "anti-K", NotifiedPerson = "Dr A", CalledAt = DateTime.Now.AddDays(2).ToString("yyyy-MM-dd HH:mm") }));
    }

    // ── #15 Antibody history card ────────────────────────────────────────

    [Fact]
    public void HistoryCard_ListsEveryConfirmedAntibody_AndFlagsEvanescentOnes()
    {
        using var iso = new IsolatedDatabase();
        Specimen(iso, "CW-H1", "M-H", DaysAgo(400));
        iso.Db.SetSpecimenFinalCall("CW-H1", "anti-Jka, anti-K", null, "TE", DateTime.Today.AddDays(-400));
        Specimen(iso, "CW-H2", "M-H", DaysAgo(30));
        iso.Db.SetSpecimenFinalCall("CW-H2", "anti-K", null, "TE", DateTime.Today.AddDays(-30));
        Specimen(iso, "CW-H3", "M-H");

        var card = AntibodyHistoryCard.For(iso.Db, iso.Db.GetSpecimen("CW-H3")!, LabSettings.CreateDefault().EvanescentAntigenList());
        var jka = Assert.Single(card, h => h.Antibody == "anti-Jka");
        Assert.True(jka.IsEvanescent);
        Assert.Contains("EVANESCENT", jka.Display);
        var k = Assert.Single(card, h => h.Antibody == "anti-K");
        Assert.False(k.IsEvanescent);
        Assert.Equal(2, k.SpecimenCount);
        Assert.DoesNotContain(card, h => h.Antibody == "anti-k");
    }

    [Fact]
    public void EvanescentList_IsCaseSensitive_AndRejectsUnknownNames()
    {
        var s = new LabSettings { EvanescentAntibodies = "Jka, e" };
        Assert.Contains("e", s.EvanescentAntigenList());
        Assert.DoesNotContain("E", s.EvanescentAntigenList());
        Assert.Null(LabSettings.EvanescentProblem("Jka, anti-Jkb, E"));
        Assert.NotNull(LabSettings.EvanescentProblem("jka"));
        Assert.Equal("Jka, Jkb", LabSettings.NormalizeEvanescent("Jka; Jkb; nonsense"));
    }

    // ── #14 Transfusion requirements ─────────────────────────────────────

    [Fact]
    public void Requirements_CombineHistory_PatientRecord_AntiCd38_AndSpecialProducts_AndCarryForward()
    {
        using var iso = new IsolatedDatabase();
        Specimen(iso, "CW-T1", "M-T", DaysAgo(200));
        iso.Db.SetSpecimenFinalCall("CW-T1", "anti-E, anti-M", null, "TE", DateTime.Today.AddDays(-200));
        iso.Db.SavePatient(new Patient { Mrn = "M-T", AntigenNegative = "Fya" });
        iso.Db.SavePatientMedication(new PatientMedication { Mrn = "M-T", AntiCd38 = true });
        iso.Db.AddSpecialProductRequirement(new SpecialProductRequirement { Mrn = "M-T", Product = SpecialProduct.Irradiated });
        Specimen(iso, "CW-T2", "M-T");

        var items = TransfusionRequirementList.For(iso.Db, iso.Db.GetSpecimen("CW-T2")!, LabSettings.CreateDefault());
        Assert.Contains(items, i => i.Antigen == "E" && i.Source.Contains("CW-T1"));
        Assert.Contains(items, i => i.Antigen == "M" && i.Note.Contains("lab policy"));
        Assert.Contains(items, i => i.Antigen == "Fya" && i.Source.Contains("patient record"));
        Assert.Contains(items, i => i.Antigen == "K" && i.Source.Contains("anti-CD38"));
        Assert.Contains(items, i => i.Kind == "special" && i.Requirement.Contains("Irradiated"));
        Assert.DoesNotContain(items, i => i.Antigen == "e");
        var summary = TransfusionRequirementList.Summary(items);
        Assert.Contains("Irradiated", summary);
    }

    // ── #12 Passive anti-D ───────────────────────────────────────────────

    [Fact]
    public void PassiveAntiD_WithinWindow_GivesReasoning_AndTiterContext()
    {
        var s = new Specimen { AccessionNumber = "P1", CollectedAt = DaysAgo(0) + " 08:00" };
        var doses = new List<RhigDose> { new() { DoseDate = DaysAgo(20), DoseMicrograms = 300 } };
        var low = new[] { new TiterResult { Antibody = "anti-D", Titer = 2, TestedOn = Today } };
        var note = PassiveAntiDAssessment.Note(s, doses, low, true, 84);
        Assert.NotNull(note);
        Assert.StartsWith("Possibly passive anti-D:", note);
        Assert.Contains("300 µg", note);
        Assert.Contains("20 day(s)", note);
        Assert.Contains("within the range usually seen", note);

        var high = new[] { new TiterResult { Antibody = "anti-D", Titer = 64, TestedOn = Today } };
        Assert.Contains("favors immune anti-D", PassiveAntiDAssessment.Note(s, doses, high, true, 84));
        Assert.Null(PassiveAntiDAssessment.Note(s, doses, low, true, 14));
        Assert.Null(PassiveAntiDAssessment.Note(s, doses, low, false, 84));
        // anti-d is not anti-D
        var lower = new[] { new TiterResult { Antibody = "anti-d", Titer = 2, TestedOn = Today } };
        Assert.Contains("No anti-D titer", PassiveAntiDAssessment.Note(s, doses, lower, true, 84));
    }

    // ── #13 Anti-CD38 ────────────────────────────────────────────────────

    [Fact]
    public void AntiCd38_Panreactive_RecommendsDtt_AndKellNegativeUnits()
    {
        var med = new PatientMedication { Mrn = "M", AntiCd38 = true, Drug = "daratumumab" };
        var note = AntiCd38Interference.Note(med, untreatedPanreactive: true, hasDttRun: false)!;
        Assert.Contains("DTT-treated", note);
        Assert.Contains("Kell", note);
        Assert.Contains("K− units", note);
        Assert.Null(AntiCd38Interference.Note(new PatientMedication { AntiCd38 = false }, true, false));
        Assert.Null(AntiCd38Interference.Note(null, true, false));
    }

    [Fact]
    public void SaveMedication_DefaultsTheDrug_AndIsANoOpWhenUnchanged()
    {
        using var iso = new IsolatedDatabase();
        iso.Db.SavePatientMedication(new PatientMedication { Mrn = "M-C", AntiCd38 = true });
        Assert.Equal("daratumumab", iso.Db.GetPatientMedication("M-C")!.Drug);
        iso.Db.SavePatientMedication(new PatientMedication { Mrn = "M-C", AntiCd38 = true, Drug = "daratumumab" });
        Assert.Single(iso.Db.GetAuditEventsForEntity("patient", "M-C"), e => e.Action == "update_patient_medication");
    }

    // ── #11 Warm autoantibody workup ─────────────────────────────────────

    [Fact]
    public void WarmAuto_RecentTransfusion_SuggestsAlloadsorption_OtherwiseAutoadsorption()
    {
        var ac = new List<(PanelRun, Reaction)>
        {
            (new PanelRun { RunId = 1, CellTreatment = CellTreatment.None, SerumTreatment = SerumTreatment.None },
             new Reaction { CellNumber = "AC", IS = "0", C37 = "0", AHG = "2+" }),
        };
        var transfused = new Specimen
        {
            AccessionNumber = "W1", DatResult = "positive", DatIgg = "positive", TransfusionStatus = "transfused",
            LastTransfusionDate = DaysAgo(10), CollectedAt = Today + " 08:00",
        };
        var plan = WarmAutoWorkup.Assess(transfused, ac, untreatedPanreactive: true, recentTransfusionWindowDays: 90);
        Assert.True(plan.Applies);
        Assert.Equal(AdsorptionMethod.Allo, plan.SuggestedMethod);
        Assert.Contains("alloadsorption", plan.Text);

        var untransfused = new Specimen { AccessionNumber = "W2", DatResult = "positive", DatIgg = "positive", TransfusionStatus = TransfusionStatus.NotTransfused };
        var auto = WarmAutoWorkup.Assess(untransfused, ac, true, 90);
        Assert.Equal(AdsorptionMethod.Auto, auto.SuggestedMethod);

        var datNegative = new Specimen { AccessionNumber = "W3", DatResult = "negative" };
        Assert.False(WarmAutoWorkup.Assess(datNegative, ac, true, 90).Applies);
    }

    [Fact]
    public void AlloadsorbedAliquot_CannotExcludeAntigensOnTheAdsorbingCells()
    {
        using var iso = new IsolatedDatabase();
        Specimen(iso, "CW-W", "M-W");
        var panel = iso.Db.AddPanel("Adsorbed", "AD-1", "V", 3, null, false);
        iso.Db.LinkSpecimenPanel("CW-W", panel);
        var run = iso.Db.AddPanelRun("CW-W", panel, CellTreatment.None, SerumTreatment.AlloAdsorptionR1R1);
        var cells = iso.Db.GetPanelCells(panel);
        foreach (var c in cells) iso.Db.SaveReaction(run, c.CellNumber, "0", "0", "0", "2+");
        iso.Db.AddAdsorptionAliquot(new AdsorptionAliquot
        {
            SpecimenId = "CW-W", Method = AdsorptionMethod.Allo, AdsorbingCells = "R1R1 lot 4", AdsorbingAntigens = "D, C, e, K", Adsorptions = 2, RunId = run,
        });

        var (_, aliquots) = WarmAutoWorkup.ForSpecimen(iso.Db, iso.Db.GetSpecimen("CW-W")!, LabSettings.CreateDefault());
        var a = Assert.Single(aliquots);
        Assert.Contains("anti-K", a.NotExcludable);
        Assert.Contains("anti-D", a.NotExcludable);
        Assert.DoesNotContain("anti-K", a.RuledOut);
        Assert.DoesNotContain("anti-k", a.NotExcludable);
        Assert.Contains("Not excludable", a.Text);
    }

    [Fact]
    public void Aliquot_RunMustBelongToTheSpecimen()
    {
        using var iso = new IsolatedDatabase();
        Specimen(iso, "CW-R1");
        Specimen(iso, "CW-R2");
        var panel = iso.Db.AddPanel("P", "RR-1", "V", 2, null, false);
        iso.Db.LinkSpecimenPanel("CW-R2", panel);
        var other = iso.Db.AddPanelRun("CW-R2", panel, CellTreatment.None, SerumTreatment.AutoAdsorption);
        Assert.Throws<ArgumentException>(() => iso.Db.AddAdsorptionAliquot(new AdsorptionAliquot
            { SpecimenId = "CW-R1", Method = AdsorptionMethod.Auto, AdsorbingCells = "own", RunId = other }));
    }

    // ── #20 Eluate interpretation ────────────────────────────────────────

    [Fact]
    public void Eluate_Interpretation_Categories()
    {
        var source = new Specimen { AccessionNumber = "S", DatResult = "positive", DatIgg = "positive", TransfusionStatus = "transfused",
            LastTransfusionDate = DaysAgo(7), CollectedAt = Today + " 08:00" };
        var eluate = new Specimen { AccessionNumber = "E", Type = "eluate", SourceAccession = "S" };

        var allo = EluateInterpretation.Interpret(eluate, source, 2, 10, new[] { "anti-Jka" }, false, 90);
        Assert.Equal("alloantibody", allo.Category);
        Assert.Contains("transfusion reaction", allo.Evidence);

        Assert.Equal("warm autoantibody", EluateInterpretation.Interpret(eluate, source, 10, 10, Array.Empty<string>(), false, 90).Category);
        var nonreactive = EluateInterpretation.Interpret(eluate, source, 0, 10, Array.Empty<string>(), false, 90);
        Assert.Equal("nonreactive eluate", nonreactive.Category);
        Assert.Contains("drug-related", nonreactive.Evidence);
        Assert.Equal("incomplete", EluateInterpretation.Interpret(eluate, source, 0, 0, Array.Empty<string>(), false, 90).Category);
        Assert.Contains("not a diagnosis", allo.Evidence);
    }

    // ── #18 Specimen age ─────────────────────────────────────────────────

    [Fact]
    public void SpecimenAge_UsesDatingDaysAfterTransfusion_AndUntransfusedWindowOtherwise()
    {
        var settings = LabSettings.CreateDefault();
        var transfused = new Specimen { AccessionNumber = "A1", CollectedAt = DaysAgo(5) + " 08:00", TransfusionStatus = "transfused", LastTransfusionDate = DaysAgo(20) };
        var warning = SpecimenAgeCheck.Warning(transfused, settings, DateTime.Now);
        Assert.NotNull(warning);
        Assert.Contains("5 day(s) old", warning);

        var fresh = new Specimen { AccessionNumber = "A2", CollectedAt = DaysAgo(2) + " 08:00", TransfusionStatus = "transfused", LastTransfusionDate = DaysAgo(20) };
        Assert.Null(SpecimenAgeCheck.Warning(fresh, settings, DateTime.Now));

        var untransfused = new Specimen { AccessionNumber = "A3", CollectedAt = DaysAgo(40) + " 08:00", TransfusionStatus = TransfusionStatus.NotTransfused };
        Assert.Null(SpecimenAgeCheck.Warning(untransfused, settings, DateTime.Now));
        settings.UntransfusedSpecimenValidityDays = 30;
        Assert.Contains("30-day validity", SpecimenAgeCheck.Warning(untransfused, settings, DateTime.Now));
    }

    [Fact]
    public void SpecimenAge_AndCriticalCall_SettingsClamp()
    {
        var s = new LabSettings { UntransfusedSpecimenValidityDays = 999, CriticalCallLookbackDays = -5 };
        s.Clamp();
        Assert.Equal(LabSettings.MaxSpecimenValidityDays, s.UntransfusedSpecimenValidityDays);
        Assert.Equal(0, s.CriticalCallLookbackDays);
    }

    // ── #19 Critical-result calls ────────────────────────────────────────

    [Fact]
    public void CriticalCalls_NewSignificantAntibodies_AreUncalledUntilRecorded()
    {
        using var iso = new IsolatedDatabase();
        Specimen(iso, "CW-C1", "M-CC", DaysAgo(300));
        iso.Db.SetSpecimenFinalCall("CW-C1", "anti-E", null, "TE", DateTime.Today.AddDays(-300));
        Specimen(iso, "CW-C2", "M-CC", DaysAgo(1));
        iso.Db.SetSpecimenFinalCall("CW-C2", "anti-E, anti-K", null, "TE", DateTime.Today.AddDays(-1));
        var settings = LabSettings.CreateDefault();
        var s = iso.Db.GetSpecimen("CW-C2")!;

        Assert.Equal(new[] { "anti-K" }, CriticalResultCalls.NewSignificantAntibodies(iso.Db, s, settings));
        var items = CriticalResultCalls.WorklistItems(iso.Db, iso.Db.GetAllSpecimens(), settings, DateTime.Now);
        Assert.Contains(items, i => i.Kind == WorklistKind.UncalledCriticalResult && i.AccessionNumber == "CW-C2");
        Assert.DoesNotContain(items, i => i.AccessionNumber == "CW-C1");

        iso.Db.AddCriticalResultCall(new CriticalResultCall { SpecimenId = "CW-C2", Antibodies = "anti-K", NotifiedPerson = "Dr Lee, attending", ReadBack = true });
        var call = Assert.Single(iso.Db.GetCriticalResultCalls("CW-C2"));
        Assert.Equal(iso.Db.Session.CurrentLogin, call.CalledBy);
        Assert.True(call.ReadBack);
        Assert.DoesNotContain(CriticalResultCalls.WorklistItems(iso.Db, iso.Db.GetAllSpecimens(), settings, DateTime.Now),
            i => i.AccessionNumber == "CW-C2");
        settings.CriticalCallLookbackDays = 0;
        Assert.Empty(CriticalResultCalls.WorklistItems(iso.Db, iso.Db.GetAllSpecimens(), settings, DateTime.Now));
    }

    [Fact]
    public void CriticalCall_ForAnti_k_DoesNotCoverAnti_K()
    {
        var calls = new[] { new CriticalResultCall { Antibodies = "anti-k" } };
        Assert.Equal(new[] { "anti-K" }, CriticalResultCalls.Uncalled(new[] { "anti-K" }, calls));
    }

    // ── #16 Grid review ──────────────────────────────────────────────────

    private static (string Path, DatabaseService Db, SettingsProvider Settings) OwnSettingsDatabase()
    {
        var path = Path.Combine(Path.GetTempPath(), $"abpanels_test_{Guid.NewGuid():N}.db");
        var settings = new SettingsProvider();
        return (path, new DatabaseService(path, new SessionContext(), settings), settings);
    }

    [Fact]
    public void GridReview_SameTechnologistIsRefused_ChangeInvalidates_AndGateBlocksConfirmation()
    {
        var (path, db, settings) = OwnSettingsDatabase();
        try
        {
            settings.Current.RequireGridReview = true;
            db.As("tech", () =>
            {
                db.AddSpecimen("CW-G", "serum", null);
                var panel = db.AddPanel("G", "G-1", "V", 2, null, false);
                db.LinkSpecimenPanel("CW-G", panel);
                db.SaveReaction("CW-G", panel, "1", "0", "0", "2+", "NT");
                db.SaveReaction("CW-G", panel, "2", "0", "0", "0", "2+");
            });

            db.As("tech", () => Assert.Throws<InvalidOperationException>(() => db.RecordGridReview("CW-G", Array.Empty<string>(), null)));
            Assert.Throws<GridReviewRequiredException>(() => db.As("tech", () => db.SetSpecimenFinalCall("CW-G", "anti-K", null, "TE")));

            db.As("tech2", () => db.RecordGridReview("CW-G", new[] { "cell 1 AHG: entered 2+, second reading 1+" }, null));
            Assert.False(GridReviewService.Status(db, "CW-G", settings.Current).IsCurrent);
            Assert.Throws<GridReviewRequiredException>(() => db.As("tech", () => db.SetSpecimenFinalCall("CW-G", "anti-K", null, "TE")));

            db.As("tech2", () => db.RecordGridReview("CW-G", Array.Empty<string>(), "agree"));
            var status = GridReviewService.Status(db, "CW-G", settings.Current);
            Assert.True(status.IsCurrent);
            Assert.Equal(GridReviewOutcome.Verified, db.GetGridReviews("CW-G")[^1].Outcome);

            var panelId = db.GetSpecimenPanels("CW-G")[0].PanelId;
            db.As("tech", () => db.SaveReaction("CW-G", panelId, "1", "0", "0", "3+", "NT"));
            var after = GridReviewService.Status(db, "CW-G", settings.Current);
            Assert.False(after.IsCurrent);
            Assert.Single(after.ChangedSinceReview);
            Assert.Contains(GridReviewService.Rows(db, "CW-G"), r => r.ChangedSinceReview && r.Entered == "3+");
            Assert.Throws<GridReviewRequiredException>(() => db.As("tech", () => db.SetSpecimenFinalCall("CW-G", "anti-K", null, "TE")));

            db.As("tech2", () => db.RecordGridReview("CW-G", Array.Empty<string>(), null));
            db.As("tech", () => db.SetSpecimenFinalCall("CW-G", "anti-K", null, "TE"));
            Assert.Equal("anti-K", db.GetSpecimen("CW-G")!.FinalAntibodies);
            Assert.Equal(3, db.GetAuditEventsForEntity("specimen", "CW-G").Count(e => e.Action == "grid_review"));
        }
        finally
        {
            db.Dispose();
            try { File.Delete(path); } catch { /* best effort cleanup */ }
        }
    }

    [Fact]
    public void GridReview_NotRequired_DoesNotBlockConfirmation()
    {
        using var iso = new IsolatedDatabase();
        Specimen(iso, "CW-GN");
        var panel = iso.Db.AddPanel("G", "GN-1", "V", 1, null, false);
        iso.Db.LinkSpecimenPanel("CW-GN", panel);
        iso.Db.SaveReaction("CW-GN", panel, "1", "0", "0", "2+", "NT");
        iso.Db.SetSpecimenFinalCall("CW-GN", "anti-K", null, "TE");
        Assert.Equal("anti-K", iso.Db.GetSpecimen("CW-GN")!.FinalAntibodies);
    }

    [Fact]
    public void GridReviewRow_FlagsADifferentReading_NotTheSameOne()
    {
        var row = new GridReviewRow { Entered = "2+" };
        Assert.False(row.IsDiscrepant);
        row.SecondReading = "2+";
        Assert.False(row.IsDiscrepant);
        row.SecondReading = "1+";
        Assert.True(row.IsDiscrepant);
        Assert.Contains("second reading 1+", row.DiscrepancyText);
    }

    // ── #17 Bench worksheet ──────────────────────────────────────────────

    [Fact]
    public void BenchWorksheet_HasTheHeader_EveryCell_AndBlankPhases()
    {
        using var iso = new IsolatedDatabase();
        Specimen(iso, "CW-B", "M-B");
        var panel = iso.Db.AddPanel("Bench", "B-7", "V", 3, null, false);
        iso.Db.LinkSpecimenPanel("CW-B", panel);
        var text = iso.Reports.GeneratePreviewText(ReportType.BenchWorksheet, "CW-B", null);
        Assert.Contains("CW-B", text);
        Assert.Contains("B-7", text);
        Assert.Contains("AHG", text);
        Assert.Contains("AC", text);
        foreach (var c in iso.Db.GetPanelCells(panel))
            Assert.Contains(c.CellNumber, text);
        Assert.True(ReportService.IsSpecimenReport(ReportType.BenchWorksheet));
    }

    // ── Archive ──────────────────────────────────────────────────────────

    [Fact]
    public void Archive_RoundTrip_KeepsSpecimenWorkupRecords()
    {
        using var iso = new IsolatedDatabase();
        Specimen(iso, "CW-ARC", "M-ARC", "2020-01-15");
        iso.Db.AddAdsorptionAliquot(new AdsorptionAliquot { SpecimenId = "CW-ARC", Method = AdsorptionMethod.Auto, AdsorbingCells = "own ZZAP", PreparedOn = "2020-01-15" });
        iso.Db.AddCriticalResultCall(new CriticalResultCall { SpecimenId = "CW-ARC", Antibodies = "anti-K", NotifiedPerson = "Dr A", CalledAt = "2020-01-16 09:00" });
        var archive = Path.Combine(Path.GetTempPath(), $"abpanels_archive_{Guid.NewGuid():N}.db");
        try
        {
            iso.Db.PurgeSpecimensCreatedBefore("2024-01-01", archive);
            Assert.Null(iso.Db.GetSpecimen("CW-ARC"));
            Assert.Empty(iso.Db.GetAdsorptionAliquots("CW-ARC"));
            iso.Db.RestoreArchive(archive);
            Assert.Single(iso.Db.GetAdsorptionAliquots("CW-ARC"));
            Assert.Single(iso.Db.GetCriticalResultCalls("CW-ARC"));
        }
        finally
        {
            try { File.Delete(archive); } catch { /* best effort cleanup */ }
        }
    }

    // ── Analysis stage ───────────────────────────────────────────────────

    [Fact]
    public void AnalysisStage_AddsWorkupNotes_WithoutChangingCandidates()
    {
        using var iso = new IsolatedDatabase();
        Specimen(iso, "CW-AN", "M-AN");
        var panel = iso.Db.AddPanel("AN", "AN-1", "V", 4, null, false);
        iso.Db.LinkSpecimenPanel("CW-AN", panel);
        foreach (var c in iso.Db.GetPanelCells(panel))
            iso.Db.SaveReaction("CW-AN", panel, c.CellNumber, "0", "0", "2+", "NT");
        var before = iso.Analyzer.AnalyzeSpecimen("CW-AN", updateDb: false);
        iso.Db.SavePatientMedication(new PatientMedication { Mrn = "M-AN", AntiCd38 = true });
        var after = iso.Analyzer.AnalyzeSpecimen("CW-AN", updateDb: false);

        Assert.Contains(after.ClinicalWorkupNotes, n => n.Contains("anti-CD38") && n.Contains("DTT"));
        Assert.Contains(after.Suggestions, s => s.StartsWith("WORKUP: ") && s.Contains("DTT"));
        Assert.Equal(before.Suspected.Keys.OrderBy(k => k, StringComparer.Ordinal), after.Suspected.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(before.RuledOut.Keys.OrderBy(k => k, StringComparer.Ordinal), after.RuledOut.Keys.OrderBy(k => k, StringComparer.Ordinal));
    }

    [Fact]
    public void Preferences_TransferTheNewSettings()
    {
        var json = PreferenceTransfer.Export(new LabSettings
            { RequireGridReview = true, UntransfusedSpecimenValidityDays = 14, CriticalCallLookbackDays = 7, EvanescentAntibodies = "Jka" }, DateTime.Now);
        foreach (var n in new[] { "requireGridReview", "untransfusedSpecimenValidityDays", "criticalCallLookbackDays", "evanescentAntibodies" })
            Assert.Contains(n, json);
        var target = LabSettings.CreateDefault();
        var preview = PreferenceTransfer.Preview(json, target);
        using var iso = new IsolatedDatabase();
        PreferenceTransfer.Apply(iso.Db, target, preview, "prefs.json");
        Assert.True(target.RequireGridReview);
        Assert.Equal(14, target.UntransfusedSpecimenValidityDays);
        Assert.Equal(7, target.CriticalCallLookbackDays);
        Assert.Equal("Jka", target.EvanescentAntibodies);
    }
}

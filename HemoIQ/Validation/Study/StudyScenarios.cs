namespace HemoIQ.Validation.Study;

/// <summary>How an antibody reacts across the test phases.</summary>
public enum AbClass
{
    /// <summary>Warm IgG: reacts at AHG only.</summary>
    IgG,
    /// <summary>IgG that also reacts weakly at 37 °C before AHG.</summary>
    IgG37,
    /// <summary>Cold IgM: immediate spin, weaker at 37 °C, nothing at AHG.</summary>
    IgM,
    /// <summary>IgM with an IgG part: IS reactivity carrying through weakly to AHG (Lewis, some anti-M, anti-E).</summary>
    IgMIgG,
}

/// <summary>
/// One antibody in a scenario. <paramref name="Homo"/> is the grade on cells homozygous
/// for the antigen (or on any positive cell when the antigen shows no dosage);
/// <paramref name="Het"/> is the grade on heterozygous cells, for dosage.
/// <paramref name="EnhancedOnly"/> (round 3 #30): a weak IgG antibody detected only by an enhanced
/// method (PEG or gel, a run token "A@PEG"); it gives nothing in tube AHG.
/// </summary>
public sealed record StudyAb(string Antigen, AbClass Class, string Homo, string? Het = null, bool EnhancedOnly = false)
{
    /// <summary>Pseudo-specificities that react with every cell rather than one antigen.</summary>
    public const string WarmAuto = "*WAA", ColdAuto = "*COLD", Htla = "*HTLA", Dara = "*DARA";

    /// <summary>An HTLA antibody to a ficin-sensitive antigen (Chido/Rodgers-like): no reactivity with enzyme-treated cells.</summary>
    public const string HtlaEnzymeSensitive = "*HTLA-CH";

    /// <summary>
    /// Rouleaux (round 3 #30): serum protein stacking every cell and the autocontrol at immediate spin and
    /// 37 °C; washing before AHG disperses it, so AHG is nonreactive.
    /// </summary>
    public const string Rouleaux = "*ROUL";

    public bool IsPanSpecific => Antigen.StartsWith('*');
    public string Name => "anti-" + Antigen;
}

/// <summary>
/// One study case. <paramref name="Panels"/> lists the runs as panel keys, optionally with a
/// treatment: "A", "A:Ficin", "A:Papain", "A:DTT", "A:Prewarm".
/// <paramref name="ExpectedPattern"/> is a reaction-pattern kind the app should report
/// (Autoantibody, HTLA, Cold, HighPrevalence...), for cases with no single specificity.
/// <paramref name="KnownLimit"/>, on the hard cases, says what the app cannot resolve from these
/// runs and how the case is expected to score; it does not change the scoring.
/// <para>Round 3 #30 adds opt-in simulator realism; every default keeps a scenario's reactions exactly as before:</para>
/// <list type="bullet">
/// <item><paramref name="Additive"/>: a cell reacting with two or more antibodies in a phase reads one grade
/// above the strongest of them (capped at 4+), instead of the strongest alone.</item>
/// <item><paramref name="Artifacts"/>: single-cell reading errors (a false-negative cell, a failed check cell,
/// a random false positive).</item>
/// <item><paramref name="RhigDaysAgo"/>: RhIG given this many days before the specimen (recorded on the specimen).</item>
/// <item><paramref name="AdsorbingPhenotype"/>: the adsorbing cells' phenotype for "X:AlloAdsorb" runs; antibodies to
/// antigens typed + on them are removed, and so is a warm autoantibody.</item>
/// <item><paramref name="Absent"/>: a negative control. These antibodies are not present, and the rule-out
/// reconsideration and the masked-antibody list must not name them; doing so is a negative-control violation and
/// makes the case at best Partial.</item>
/// </list>
/// <paramref name="ExpectedPattern"/> may list alternatives separated by "|" (any one is accepted). Besides the
/// engine's reaction-pattern kinds, the study reads "ProbablyPassiveAntiD" and "PossiblyPassiveAntiD" from the
/// passive anti-D assessment.
/// </summary>
public sealed record StudyScenario(
    string Id,
    string Title,
    string ClinicalNote,
    string[] Expected,
    StudyAb[] Antibodies,
    string[] Panels,
    string? Phenotype = null,
    string? ExpectedPattern = null,
    string SpecimenType = "plasma",
    string? History = null,
    string? KnownLimit = null,
    bool Additive = false,
    StudyArtifact[]? Artifacts = null,
    int? RhigDaysAgo = null,
    string? AdsorbingPhenotype = null,
    string[]? Absent = null)
{
    /// <summary>
    /// True when the scenario plants a reading error that can make a present antibody look ruled out: a
    /// cell-level artifact, an expired panel lot, or an antibody seen only by PEG or gel. The release
    /// self-test allows false rule-outs only on these (they measure the rule-out reconsideration, round 3 #30).
    /// </summary>
    public bool HasPlantedReadingError =>
        Artifacts is { Length: > 0 } || Antibodies.Any(a => a.EnhancedOnly)
        || Panels.Any(t => StudyPanels.Find(AntibodyStudyRunner.StudyRun.Parse(t).PanelKey).ExpiredDaysAgo != null);
}

/// <summary>A single-cell reading error in the study simulator (round 3 #30).</summary>
public enum StudyArtifactKind
{
    /// <summary>The cell reads 0 in every phase although an antibody should react; the check cell reacts (the error is not detectable).</summary>
    FalseNegative,
    /// <summary>The cell reads 0 in every phase and its check cell does not react either (inadequate washing, AHG not added).</summary>
    FailedCheckCell,
    /// <summary>The cell reacts at AHG (at <see cref="StudyArtifact.Grade"/>) although no antibody explains it.</summary>
    FalsePositive,
}

/// <summary>One reading error: on run <paramref name="Run"/> (its token, "A" or "A@PEG"), cell <paramref name="Cell"/>.</summary>
public sealed record StudyArtifact(string Run, string Cell, StudyArtifactKind Kind, string Grade = "1+");

public static class StudyScenarios
{
    private static StudyScenario S(string id, string title, string note, string panels, params StudyAb[] abs) =>
        new(id, title, note, abs.Where(a => !a.IsPanSpecific).Select(a => a.Name).Distinct().ToArray(), abs,
            panels.Split(',', StringSplitOptions.RemoveEmptyEntries));

    private static StudyScenario P(string id, string title, string note, string panels, string? phenotype,
        string? pattern, params StudyAb[] abs) =>
        S(id, title, note, panels, abs) with { Phenotype = phenotype, ExpectedPattern = pattern };

    private static StudyAb G(string ag, string homo, string? het = null) => new(ag, AbClass.IgG, homo, het);
    private static StudyAb G37(string ag, string homo, string? het = null) => new(ag, AbClass.IgG37, homo, het);
    private static StudyAb M(string ag, string homo, string? het = null) => new(ag, AbClass.IgM, homo, het);
    private static StudyAb MG(string ag, string homo, string? het = null) => new(ag, AbClass.IgMIgG, homo, het);

    /// <summary>Batch 1: common single specificities, cold antibodies, low-incidence, and classic combinations.</summary>
    public static readonly StudyScenario[] Batch1 =
    {
        S("B1-01", "Anti-D, alloimmune", "D-negative multiparous woman; strong IgG anti-D.", "A", G("D", "3+")),
        S("B1-02", "Anti-D, weak passive (RhIG)", "Antenatal RhIG given 4 weeks ago; weak AHG reactivity.", "A", G("D", "1+")),
        S("B1-03", "Anti-C", "R2R2 patient; anti-C with dosage (CC > Cc).", "A", G("C", "3+", "2+")),
        S("B1-04", "Anti-E", "Transfused R1R1 patient; IgG anti-E, EE > Ee.", "A", G("E", "3+", "2+")),
        S("B1-05", "Anti-E, naturally occurring IgM/IgG", "Never transfused; anti-E reacting from IS through AHG.", "A", MG("E", "2+", "1+")),
        S("B1-06", "Anti-c", "R1R1 patient after transfusion; anti-c with dosage.", "A", G("c", "3+", "2+")),
        S("B1-07", "Anti-e", "R2R2 patient; anti-e with dosage.", "A", G("e", "3+", "2+")),
        S("B1-08", "Anti-K", "Sickle-cell patient, multiply transfused; IgG anti-K.", "A", G("K", "3+")),
        S("B1-09", "Anti-k (high-incidence)", "K+k- patient (very rare); anti-k reacts with every k+ cell.", "A", G("k", "3+")),
        S("B1-10", "Anti-Fya", "Transfused patient; anti-Fya, Fy(a+b-) > Fy(a+b+).", "A", G("Fya", "3+", "2+")),
        S("B1-11", "Anti-Fyb", "Anti-Fyb with marked dosage.", "A", G("Fyb", "2+", "1+")),
        S("B1-12", "Anti-Jka, moderate dosage", "Delayed hemolytic transfusion reaction workup; anti-Jka, Jk(a+b-) 2+, Jk(a+b+) w+.", "A", G("Jka", "2+", "w+")),
        S("B1-13", "Anti-Jka, weak, homozygous-only", "Evanescent anti-Jka; only Jk(a+b-) cells react.", "A", G("Jka", "1+", "0")),
        S("B1-14", "Anti-Jkb", "Anti-Jkb, dosage.", "A", G("Jkb", "2+", "1+")),
        S("B1-15", "Anti-S", "Anti-S, IgG.", "A", G37("S", "2+", "1+")),
        S("B1-16", "Anti-s", "Anti-s (S+s- patient), two panels.", "A,B", G("s", "2+", "1+")),
        S("B1-17", "Anti-M, cold", "Pediatric patient; IgM anti-M at IS, MM > MN.", "A", M("M", "2+", "w+")),
        S("B1-18", "Anti-N, cold, weak", "Weak IgM anti-N at IS.", "A", M("N", "1+", "w+")),
        S("B1-19", "Anti-Lea", "Le(a-b-) pregnant patient; anti-Lea IS 2+, weak at AHG.", "A", MG("Lea", "2+")),
        S("B1-20", "Anti-Leb", "Le(a-b-) patient; weak cold anti-Leb.", "A", M("Leb", "1+")),
        S("B1-21", "Anti-P1", "P1-negative patient; IS anti-P1.", "A", M("P1", "2+")),
        S("B1-22", "Anti-Kpa (low-incidence)", "Only the single Kp(a+) cell reacts.", "A", G("Kpa", "2+")),
        S("B1-23", "Anti-Lua (low-incidence)", "Mixed-field-like weak IS/AHG reactivity on the one Lu(a+) cell.", "A", MG("Lua", "1+")),
        S("B1-24", "Anti-Cw (low-incidence)", "Two R1wR1 cells on two panels react.", "A,B", G("Cw", "2+")),
        S("B1-25", "Anti-D + anti-C", "D-negative woman; anti-D with anti-C (G-antigen question).", "A", G("D", "3+"), G("C", "2+", "1+")),
        S("B1-26", "Anti-E + anti-c", "R1R1 patient; the classic anti-E with anti-c, two panels.", "A,B", G("E", "3+", "2+"), G("c", "2+", "1+")),
        S("B1-27", "Anti-E + anti-K", "Common combination in transfused patients.", "A", G("E", "3+", "2+"), G("K", "3+")),
        S("B1-28", "Anti-Fya + anti-Jkb", "Two panels; mixed-strength IgG antibodies.", "A,B", G("Fya", "3+", "2+"), G("Jkb", "2+", "1+")),
        S("B1-29", "Anti-K + anti-Fya", "Two IgG antibodies, one panel.", "A", G("K", "3+"), G("Fya", "2+", "1+")),
        S("B1-30", "Anti-c + anti-E + anti-Jka", "Triple antibody, chronically transfused, two panels.", "A,B",
            G("c", "2+", "1+"), G("E", "3+", "2+"), G("Jka", "2+", "1+")),
        S("B1-31", "Anti-Fyb + anti-E", "Two panels.", "A,B", G("Fyb", "2+", "1+"), G("E", "3+", "2+")),
        S("B1-32", "Anti-S + anti-K", "Two panels.", "A,B", G("S", "2+", "1+"), G("K", "3+")),
        S("B1-33", "No antibody (negative panel)", "Positive screen that did not reproduce; all cells negative.", "A"),
    };

    /// <summary>
    /// Batch 2: the batch-1 failures retried with the separation panel C, treated runs (ficin,
    /// papain, DTT, prewarm), patient phenotypes, and autoantibody / HTLA / high-prevalence patterns.
    /// </summary>
    public static readonly StudyScenario[] Batch2 =
    {
        S("B2-01", "Anti-c with separation panel", "R1R1 patient; panel A plus panel C (three more c- cells).", "A,C", G("c", "3+", "2+")),
        S("B2-02", "Anti-e with separation panel", "R2R2 patient; panel C adds three e- cells.", "A,C", G("e", "3+", "2+")),
        S("B2-03", "Anti-K with separation panel", "Panel C adds four K+ cells.", "A,C", G("K", "3+")),
        P("B2-04", "Anti-k with a KK cell", "K+k- patient; panel C cell 11 is K+k-. Phenotype K+k-.", "A,C", "K+ k-", "HighPrevalence", G("k", "3+")),
        S("B2-05", "Anti-K + anti-Fya with separation panel", "Batch-1 miss retried with panel C.", "A,C", G("K", "3+"), G("Fya", "2+", "1+")),
        S("B2-06", "Anti-E + anti-c with E+c- cell", "R1R1 patient; panel C cell 1 (R1Rz) is E+c-.", "A,C", G("E", "3+", "2+"), G("c", "2+", "1+")),
        P("B2-07", "Anti-c + anti-E + anti-Jka, three panels + phenotype", "Batch-1 miss retried; patient R1R1 Jk(a-b+).", "A,B,C",
            "R1R1 Jk(a-b+)", null, G("c", "2+", "1+"), G("E", "3+", "2+"), G("Jka", "2+", "1+")),
        S("B2-08", "Anti-Fya + anti-E, ficin", "Ficin destroys Fya and enhances E: E reactivity should stand out on the ficin run.", "A,A:Ficin",
            G("Fya", "3+", "2+"), G("E", "2+", "1+")),
        S("B2-09", "Anti-M (IgG) + anti-Jka, ficin", "Ficin removes the anti-M and enhances the anti-Jka.", "A,A:Ficin",
            G("M", "2+", "1+"), G("Jka", "1+", "w+")),
        S("B2-10", "Anti-S + anti-c, papain", "Papain removes S reactivity; anti-c remains, enhanced.", "B,B:Papain",
            G("S", "2+", "1+"), G("c", "2+", "1+")),
        S("B2-11", "Anti-K + anti-Jkb, DTT", "DTT destroys K; the anti-Jkb remains on the DTT run.", "A,A:DTT",
            G("K", "3+"), G("Jkb", "2+", "1+")),
        S("B2-12", "Anti-D on ficin cells only", "Enzyme panel alone: D enhanced.", "A:Ficin", G("D", "2+")),
        S("B2-13", "Weak anti-Jka enhanced by ficin", "Untreated only homozygous w+; ficin brings out heterozygous cells.", "A,A:Ficin", G("Jka", "w+", "0")),
        S("B2-14", "Anti-E + anti-c, R1R1 phenotype", "Batch-1 partial retried with the patient phenotype R1R1 recorded.", "A,B", G("E", "3+", "2+"), G("c", "2+", "1+")) with { Phenotype = "R1R1" },
        P("B2-15", "Warm autoantibody", "DAT-positive warm AIHA; all cells and the autocontrol 2+ at AHG.", "A", null, "Autoantibody", new StudyAb(StudyAb.WarmAuto, AbClass.IgG, "2+")),
        P("B2-16", "Cold autoantibody (anti-I)", "Cold agglutinin; all cells and autocontrol at IS.", "A", null, "Cold", new StudyAb(StudyAb.ColdAuto, AbClass.IgM, "2+")),
        P("B2-17", "HTLA-like antibody", "Weak, variable AHG reactivity on all cells, autocontrol negative.", "A", null, "HTLA", new StudyAb(StudyAb.Htla, AbClass.IgG, "1+", "w+")),
        S("B2-18", "Anti-G", "D-negative woman, never given RhIG; reacts with D+ or C+ cells. Reported as anti-D + anti-C.", "A,C",
            G("D", "2+"), G("C", "2+")),
        S("B2-19", "Anti-D + anti-K", "Two panels.", "A,C", G("D", "3+"), G("K", "2+")),
        S("B2-20", "Anti-C + anti-e", "R2R2 patient; panels A and C.", "A,C", G("C", "2+", "1+"), G("e", "3+", "2+")),
        P("B2-21", "Anti-Fya + anti-Fyb", "Fy(a-b-) sickle-cell patient; only the R0 Fy(a-b-) cells are nonreactive.", "A,C", "Fy(a-b-)", null,
            G("Fya", "2+"), G("Fyb", "2+")),
        S("B2-22", "Anti-M, IgG (warm)", "Anti-M reacting at AHG, MM > MN.", "A", G("M", "2+", "1+")),
        P("B2-23", "Anti-Lea + anti-Leb", "Le(a-b-) pregnant patient; cold Lewis antibodies.", "A,B", "Le(a-b-)", null, MG("Lea", "2+"), M("Leb", "1+")),
        S("B2-24", "Anti-P1 + anti-K", "Cold anti-P1 masking an IgG anti-K at IS.", "A,C", M("P1", "2+"), G("K", "3+")),
        S("B2-25", "Anti-E + anti-Jka + anti-K", "Three IgG antibodies, three panels.", "A,B,C", G("E", "3+", "2+"), G("Jka", "2+", "1+"), G("K", "2+")),
        S("B2-26", "Anti-s + anti-Fya", "S+s- patient; panels B and C.", "B,C", G("s", "2+", "1+"), G("Fya", "2+", "1+")),
        S("B2-27", "Anti-M (cold) + anti-K, prewarm", "Prewarmed run removes the cold anti-M; anti-K remains.", "A,A:Prewarm",
            M("M", "2+", "1+"), G("K", "3+")),
        S("B2-28", "Anti-D + anti-C + anti-E", "D-negative patient alloimmunized to D, C and E.", "A,C", G("D", "3+"), G("C", "2+", "1+"), G("E", "2+", "1+")),
        S("B2-29", "Anti-Jkb + anti-S", "Panels A and C.", "A,C", G("Jkb", "2+", "1+"), G("S", "2+", "1+")),
        S("B2-30", "Anti-Fyb, weak, homozygous-only", "Only Fy(a-b+) cells react.", "A,C", G("Fyb", "1+", "0")),
        S("B2-31", "No antibody, three panels", "Negative workup on all panels.", "A,B,C"),
    };

    /// <summary>
    /// Batch 3: panel D (14 cells), multi-antibody mixes up to four specificities, eluates,
    /// antibody history, combined enzyme + DTT runs, high-prevalence antibodies, and
    /// autoantibodies masking an alloantibody.
    /// </summary>
    public static readonly StudyScenario[] Batch3 =
    {
        S("B3-01", "Anti-D + anti-C + anti-K", "D-negative transfused woman; panels A and D.", "A,D", G("D", "3+"), G("C", "2+", "1+"), G("K", "2+")),
        S("B3-02", "Anti-E + anti-Fya", "Panels A and D.", "A,D", G("E", "3+", "2+"), G("Fya", "2+", "1+")),
        S("B3-03", "Anti-c + anti-K", "R1R1 K- patient; panels A and C.", "A,C", G("c", "3+", "2+"), G("K", "3+")),
        S("B3-04", "Anti-e + anti-K", "R2R2 patient; panels C and D.", "C,D", G("e", "3+", "2+"), G("K", "2+")),
        S("B3-05", "Anti-Jka + anti-Fyb", "Panels A and D.", "A,D", G("Jka", "2+", "1+"), G("Fyb", "2+", "1+")),
        S("B3-06", "Anti-Jkb + anti-K", "Panels C and D.", "C,D", G("Jkb", "2+", "1+"), G("K", "3+")),
        S("B3-07", "Anti-S + anti-Fya + anti-K", "Sickle-cell patient; three panels.", "A,C,D", G("S", "2+", "1+"), G("Fya", "2+", "1+"), G("K", "3+")),
        S("B3-08", "Anti-Kpa + anti-E", "Low-incidence anti-Kpa with anti-E; panels A and D (two Kp(a+) cells).", "A,D", G("Kpa", "2+"), G("E", "3+", "2+")),
        S("B3-09", "Anti-Jsa (low-incidence)", "Four Js(a+) cells from Black donors across panels A, C and D.", "A,C,D", G("Jsa", "2+")),
        P("B3-10", "Anti-Lub (high-incidence)", "Lu(a+b-) patient; every panel cell is Lu(b+).", "A,D", "Lu(a+b-)", "HighPrevalence", G("Lub", "2+")),
        P("B3-11", "Anti-Kpb (high-incidence)", "Kp(a+b-) patient; every cell is Kp(b+).", "A,D", "Kp(a+b-)", "HighPrevalence", G("Kpb", "3+")),
        S("B3-12", "Eluate: anti-c", "DAT-positive post-transfusion (DHTR); eluate tested at AHG.", "A,D", G("c", "2+", "1+")) with { SpecimenType = "eluate" },
        S("B3-13", "Eluate: anti-K", "Hemolytic disease of the fetus and newborn; cord cell eluate.", "A,C", G("K", "2+")) with { SpecimenType = "eluate" },
        S("B3-14", "Anti-E, weak, with history", "Known anti-E from 2019; now weak, homozygous EE cells only.", "A,C", G("E", "1+", "0")) with { History = "anti-E" },
        S("B3-15", "Anti-Jka, evanescent, with history", "Known anti-Jka; now weak w+ on homozygous cells only.", "A,D", G("Jka", "w+", "0")) with { History = "anti-Jka" },
        S("B3-16", "Anti-M (cold) + anti-Fya", "Cold anti-M at IS with warm anti-Fya at AHG.", "A,D", M("M", "2+", "1+"), G("Fya", "2+", "1+")),
        S("B3-17", "Anti-Lea + anti-K", "Le(a-b-) patient; panels A and C.", "A,C", MG("Lea", "2+"), G("K", "3+")),
        S("B3-18", "Anti-P1 + anti-Jka", "Cold anti-P1 with IgG anti-Jka.", "A,D", M("P1", "2+"), G("Jka", "2+", "1+")),
        S("B3-19", "Anti-E + anti-c + anti-K + anti-Fya", "Four antibodies, multiply transfused thalassemia patient; four panels.", "A,B,C,D",
            G("E", "3+", "2+"), G("c", "2+", "1+"), G("K", "3+"), G("Fya", "2+", "1+")),
        S("B3-20", "Anti-D + anti-E", "D-negative patient; panels A and D.", "A,D", G("D", "3+"), G("E", "2+", "1+")),
        S("B3-21", "Anti-D + anti-C + anti-Fya", "Panels C and D.", "C,D", G("D", "3+"), G("C", "2+", "1+"), G("Fya", "2+", "1+")),
        S("B3-22", "Anti-Fyb + anti-Jkb, ficin", "Ficin destroys Fyb and enhances Jkb.", "A,A:Ficin", G("Fyb", "2+", "1+"), G("Jkb", "2+", "1+")),
        S("B3-23", "Anti-E + anti-K, DTT", "DTT removes the anti-K; anti-E remains.", "C,C:DTT", G("E", "3+", "2+"), G("K", "3+")),
        S("B3-24", "Anti-Fya + anti-K, ficin + DTT", "Ficin removes Fya, DTT removes K: each treated run isolates the other antibody.", "A,A:Ficin,A:DTT",
            G("Fya", "2+", "1+"), G("K", "3+")),
        S("B3-25", "Anti-s + anti-Jkb", "Panels B and D.", "B,D", G("s", "2+", "1+"), G("Jkb", "2+", "1+")),
        S("B3-26", "Anti-e, weak with dosage", "R2R2 patient; three panels, ee 1+, Ee w+.", "A,C,D", G("e", "1+", "w+")),
        P("B3-27", "Warm autoantibody masking anti-E", "DAT-positive WAIHA with underlying anti-E; adsorption not yet done.", "A,C", null, "Autoantibody",
            new StudyAb(StudyAb.WarmAuto, AbClass.IgG, "1+"), G("E", "3+", "2+")),
        P("B3-28", "Cold autoantibody + anti-K, prewarm", "Cold agglutinin removed by prewarm; anti-K remains.", "A,A:Prewarm,C:Prewarm", null, "Cold",
            new StudyAb(StudyAb.ColdAuto, AbClass.IgM, "2+"), G("K", "3+")),
        S("B3-29", "Anti-Xga", "Xg(a-) male patient; anti-Xga at AHG.", "A,D", G("Xga", "1+")),
        S("B3-30", "Anti-C on panel D", "Single 14-cell panel.", "D", G("C", "2+", "1+")),
        S("B3-31", "Anti-Fya on panel D", "Single 14-cell panel.", "D", G("Fya", "3+", "2+")),
        S("B3-32", "Anti-Jkb, weak, homozygous-only", "Only Jk(a-b+) cells react.", "A,D", G("Jkb", "1+", "0")),
    };

    private static StudyAb Dara() => new(StudyAb.Dara, AbClass.IgG, "2+");

    /// <summary>
    /// Batch 4: batch-1 single specificities repeated on the 14-cell panel D (panel limit vs app limit),
    /// daratumumab (anti-CD38) interference resolved with DTT, and further mixes.
    /// </summary>
    public static readonly StudyScenario[] Batch4 =
    {
        S("B4-01", "Anti-D, panel D", "Single 14-cell panel.", "D", G("D", "3+")),
        S("B4-02", "Anti-E, panel D", "Single 14-cell panel.", "D", G("E", "3+", "2+")),
        S("B4-03", "Anti-c, panel D", "Single 14-cell panel.", "D", G("c", "3+", "2+")),
        S("B4-04", "Anti-e, panel D", "Single 14-cell panel.", "D", G("e", "3+", "2+")),
        S("B4-05", "Anti-K, panel D", "Single 14-cell panel (four K+ cells).", "D", G("K", "3+")),
        S("B4-06", "Anti-Fyb, panel D", "Single 14-cell panel.", "D", G("Fyb", "2+", "1+")),
        S("B4-07", "Anti-Jka, panel D", "Single 14-cell panel, dosage.", "D", G("Jka", "2+", "w+")),
        S("B4-08", "Anti-Jkb, panel D", "Single 14-cell panel, dosage.", "D", G("Jkb", "2+", "1+")),
        S("B4-09", "Anti-S, panel D", "Single 14-cell panel.", "D", G("S", "2+", "1+")),
        S("B4-10", "Anti-s, panel D", "Single 14-cell panel.", "D", G("s", "2+", "1+")),
        S("B4-11", "Anti-M (cold), panel D", "Single 14-cell panel.", "D", M("M", "2+", "w+")),
        S("B4-12", "Anti-N (cold), panel D", "Single 14-cell panel.", "D", M("N", "1+", "w+")),
        S("B4-13", "Anti-Lea, panel D", "Single 14-cell panel.", "D", MG("Lea", "2+")),
        S("B4-14", "Anti-Leb, panel D", "Single 14-cell panel.", "D", M("Leb", "1+")),
        S("B4-15", "Anti-P1, panel D", "Single 14-cell panel.", "D", M("P1", "2+")),
        S("B4-16", "Anti-c + anti-E, panel D", "R1R1 patient; single 14-cell panel.", "D", G("c", "2+", "1+"), G("E", "3+", "2+")),
        S("B4-17", "Anti-K + anti-Fya, panel D", "Single 14-cell panel.", "D", G("K", "3+"), G("Fya", "2+", "1+")),
        S("B4-18", "Anti-E + anti-K", "Panels C and D.", "C,D", G("E", "3+", "2+"), G("K", "3+")),
        P("B4-19", "Anti-c + anti-E + anti-K, phenotype", "R1R1 K- patient; panels C and D.", "C,D", "R1R1 K-", null,
            G("c", "2+", "1+"), G("E", "3+", "2+"), G("K", "3+")),
        P("B4-20", "Daratumumab interference", "Myeloma patient on anti-CD38; all cells 2+ at AHG, autocontrol negative; DTT-treated cells negative.",
            "A,A:DTT", null, "DttDestroyed", Dara()),
        S("B4-21", "Daratumumab + anti-E", "Anti-CD38 interference; DTT panel shows the underlying anti-E.", "C,C:DTT", Dara(), G("E", "3+", "2+")),
        S("B4-22", "Daratumumab + anti-Jkb", "Anti-CD38 interference; DTT panel shows anti-Jkb.", "A,A:DTT", Dara(), G("Jkb", "2+", "1+")),
        S("B4-23", "Anti-Fya + anti-Jka + anti-S", "Three panels.", "A,C,D", G("Fya", "2+", "1+"), G("Jka", "2+", "1+"), G("S", "2+", "1+")),
        S("B4-24", "Anti-C + anti-E", "R0r patient (Dce/ce) making anti-C and anti-E; panels A and D.", "A,D", G("C", "2+", "1+"), G("E", "3+", "2+")),
        S("B4-25", "Anti-D + anti-C + anti-E + anti-K", "D-negative, multiply transfused; panels C and D.", "C,D", G("D", "3+"), G("C", "2+", "1+"), G("E", "2+", "1+"), G("K", "2+")),
        S("B4-26", "Anti-Fyb + anti-S, papain", "Papain removes both Fyb and S reactivity.", "D,D:Papain", G("Fyb", "2+", "1+"), G("S", "2+", "1+")),
        S("B4-27", "Anti-Jkb + anti-M (IgG), ficin", "Ficin removes anti-M, enhances anti-Jkb.", "D,D:Ficin", G("Jkb", "2+", "1+"), G("M", "2+", "1+")),
        S("B4-28", "Anti-Lua + anti-K", "Low-incidence anti-Lua (three Lu(a+) cells on A and D) with anti-K.", "A,D", MG("Lua", "1+"), G("K", "3+")),
        S("B4-29", "Anti-E + anti-Leb", "Panels A and D.", "A,D", G("E", "3+", "2+"), M("Leb", "1+")),
        S("B4-30", "Anti-M (IgG) + anti-c", "Panels A and C.", "A,C", G("M", "2+", "1+"), G("c", "2+", "1+")),
        S("B4-31", "Anti-e + anti-Jka", "R2R2 patient; panels C and D.", "C,D", G("e", "3+", "2+"), G("Jka", "2+", "1+")),
        P("B4-32", "Warm autoantibody + anti-K", "WAIHA with anti-K; no adsorption yet.", "A,C", null, "Autoantibody",
            new StudyAb(StudyAb.WarmAuto, AbClass.IgG, "1+"), G("K", "3+")),
        S("B4-33", "Anti-K, weak", "Weak 1+ anti-K, panel D.", "D", G("K", "1+")),
        S("B4-34", "No antibody, panel D", "Negative workup.", "D"),
    };

    /// <summary>Batch 5 fixed cases: RhIG with anti-C, partial D, IgM-only anti-E, weak cold mixes.</summary>
    public static readonly StudyScenario[] Batch5Fixed =
    {
        S("B5-01", "Passive anti-D (RhIG) + anti-C", "Pregnant D-negative woman after RhIG, with alloanti-C.", "A,D", G("D", "1+"), G("C", "2+", "1+")),
        P("B5-02", "Anti-D in a partial-D patient", "Patient types D+ (partial DVI suspected) yet makes anti-D.", "A,D", "D+ C+ c+ E- e+", null, G("D", "2+")),
        S("B5-03", "Anti-E, IgM only", "Naturally occurring anti-E reacting at IS only.", "A,D", M("E", "2+", "1+")),
        S("B5-04", "Anti-M + anti-P1, cold", "Two cold antibodies at IS.", "A,D", M("M", "2+", "1+"), M("P1", "1+")),
        S("B5-05", "Anti-Fya, papain", "Papain panel only: anti-Fya invisible; untreated panel shows it.", "C,C:Papain", G("Fya", "3+", "2+")),
        S("B5-06", "Anti-Jka + anti-E, ficin", "Kidd and Rh both enhanced on ficin.", "D,D:Ficin", G("Jka", "1+", "w+"), G("E", "2+", "1+")),
    };

    // Approximate share of alloantibodies in transfused patients (literature-weighted).
    private static readonly (string Ag, int Weight)[] Frequency =
    {
        ("E", 22), ("K", 18), ("D", 10), ("c", 8), ("Fya", 8), ("Jka", 7), ("C", 5), ("M", 5), ("Lea", 5),
        ("S", 4), ("Jkb", 3), ("e", 2), ("Fyb", 2), ("s", 1), ("N", 1), ("Leb", 2), ("P1", 2), ("Cw", 1), ("Kpa", 1),
    };

    private static readonly HashSet<(string, string)> Impossible = new()
    {
        ("C", "c"), ("E", "e"), ("M", "N"), ("S", "s"), ("Jka", "Jkb"), ("D", "c"), ("D", "e"), ("c", "e"),
    };

    private static readonly HashSet<string> Cold = new() { "M", "N", "Leb", "P1" };
    private static readonly HashSet<string> Dosage = new() { "C", "c", "E", "e", "Jka", "Jkb", "Fya", "Fyb", "M", "N", "S", "s" };

    /// <summary>
    /// Randomized, literature-weighted cases: one to three compatible antibodies, one or two
    /// panels, IgG at AHG (cold antibodies at IS, Lewis IS-to-AHG), strength 1+ to 3+ with dosage.
    /// Seeded, so the same cases are generated on every run.
    /// </summary>
    public static StudyScenario[] Random(string prefix, int count, int seed, int maxPanels = 2, bool phenotypes = false,
        int minPanels = 1, bool enzymeRuns = false, bool weak = false)
    {
        var rng = new System.Random(seed);
        var ladder = new[] { "0", "w+", "1+", "2+", "3+" };
        var grades = weak ? new[] { "w+", "1+", "2+" } : new[] { "1+", "2+", "3+" };
        var list = new List<StudyScenario>();
        string Pick()
        {
            int roll = rng.Next(Frequency.Sum(f => f.Weight));
            foreach (var (ag, w) in Frequency) { if (roll < w) return ag; roll -= w; }
            return "E";
        }
        for (int i = 1; i <= count; i++)
        {
            int n = rng.NextDouble() switch { < 0.5 => 1, < 0.85 => 2, _ => 3 };
            var chosen = new List<string>();
            while (chosen.Count < n)
            {
                var ag = Pick();
                if (chosen.Contains(ag) || chosen.Any(c => Impossible.Contains((c, ag)) || Impossible.Contains((ag, c)))) continue;
                chosen.Add(ag);
            }
            var abs = chosen.Select(ag =>
            {
                var g = grades[rng.Next(grades.Length)];
                var het = Dosage.Contains(ag) ? ladder[Array.IndexOf(ladder, g) - 1] : null;
                return ag == "Lea" ? MG(ag, g) : Cold.Contains(ag) ? M(ag, g, het) : G(ag, g, het);
            }).ToArray();
            var keys = new[] { "A", "B", "C", "D" }.OrderBy(_ => rng.Next()).Take(rng.Next(minPanels, maxPanels + 1)).OrderBy(k => k).ToList();
            var withPhenotype = phenotypes && rng.Next(2) == 0;
            var withFicin = enzymeRuns && rng.Next(2) == 0;
            // An antibody whose antigen is on no cell of the chosen panels cannot react: leave it out.
            var cells = keys.SelectMany(k => StudyPanels.All.First(p => p.Key == k).Cells).Select(StudyPanels.Antigens).ToList();
            abs = abs.Where(a => cells.Any(c => c[a.Antigen] == "+")).ToArray();
            if (abs.Length == 0) { i--; continue; }
            var scenario = S($"{prefix}-R{i:00}", (weak ? "Random weak: " : "Random: ") + string.Join(" + ", abs.Select(a => a.Name)),
                "Literature-weighted random case.", string.Join(",", withFicin ? keys.Append(keys[0] + ":Ficin") : keys), abs);
            if (withPhenotype)
                scenario = scenario with { Phenotype = string.Join(" ", abs.Select(a => a.Antigen + "-")) };
            list.Add(scenario);
        }
        return list.ToArray();
    }

    public static readonly StudyScenario[] Batch5 = Batch5Fixed.Concat(Random("B5", 60, 20261220)).ToArray();

    /// <summary>Batch 6: 60 more random cases, one to three panels, half with the patient's antigen-negative phenotype recorded.</summary>
    public static readonly StudyScenario[] Batch6 = Random("B6", 60, 20261221, maxPanels: 3, phenotypes: true);

    /// <summary>Batch 7: 60 random cases on two or three panels, half with a ficin-treated run of the first panel.</summary>
    public static readonly StudyScenario[] Batch7 = Random("B7", 60, 20261222, maxPanels: 3, phenotypes: true, minPanels: 2, enzymeRuns: true);

    /// <summary>
    /// Batch 8: 45 random cases at ordinary strength and 45 weak ones (w+ to 2+, heterozygous cells
    /// one grade weaker, so weak dosage antibodies react only with homozygous cells).
    /// </summary>
    public static readonly StudyScenario[] Batch8 =
        Random("B8", 45, 20261223, maxPanels: 2, phenotypes: true)
            .Concat(Random("B8W", 45, 20261224, maxPanels: 2, phenotypes: true, weak: true)).ToArray();

    private static StudyAb Waa(string grade = "2+") => new(StudyAb.WarmAuto, AbClass.IgG, grade);

    /// <summary>
    /// Batch 9: harder real-world cases: warm autoantibody with underlying alloantibodies (with and
    /// without an autoadsorbed aliquot), passive anti-D after RhIG, HTLA antibodies, and daratumumab
    /// (anti-CD38) panreactivity. Some cannot be resolved from the runs given; their
    /// <see cref="StudyScenario.KnownLimit"/> says so and how they are expected to score.
    /// </summary>
    public static readonly StudyScenario[] Batch9 =
    {
        P("B9-01", "Warm autoantibody + anti-E, autoadsorbed", "WAIHA, DAT 2+; the autoadsorbed aliquot shows the underlying anti-E.",
            "A,A:AutoAdsorb,C:AutoAdsorb", null, "Autoantibody", Waa(), G("E", "3+", "2+")),
        P("B9-02", "Warm autoantibody + anti-Jka + anti-K, autoadsorbed", "WAIHA after transfusion; adsorbed aliquots on two panels.",
            "A,A:AutoAdsorb,D:AutoAdsorb", null, "Autoantibody", Waa(), G("Jka", "2+", "1+"), G("K", "3+")),
        P("B9-03", "Warm autoantibody + anti-c, no adsorption yet", "WAIHA; the autoantibody reacts 2+ with every cell, anti-c 3+.",
            "A,C", null, "Autoantibody", Waa(), G("c", "3+", "2+")) with
            { KnownLimit = "Expected partial: every cell and the autocontrol react, so anti-c is masked until an adsorbed aliquot is tested; the Autoantibody pattern should be reported." },
        S("B9-04", "Passive anti-D after RhIG", "RhIG 300 µg given at 28 weeks, 3 weeks ago; weak anti-D, w+ at AHG.", "A,D", G("D", "w+")),
        S("B9-05", "Passive anti-D after RhIG + anti-C", "RhIG given 4 weeks ago; weak anti-D with an immune anti-C (G question).", "A,C",
            G("D", "1+"), G("C", "2+", "1+")),
        P("B9-06", "HTLA, ficin-sensitive (Ch/Rg-like)", "Weak, variable AHG reactivity on every cell, none on ficin-treated cells; autocontrol negative.",
            "A,A:Ficin", null, "HTLA", new StudyAb(StudyAb.HtlaEnzymeSensitive, AbClass.IgG, "1+", "w+")) with
            { KnownLimit = "Expected partial: losing every reaction on ficin-treated cells also fits ficin-sensitive alloantibodies (anti-M, anti-N), which then meet 3 + 3; Ch/Rg are not typed on panels, so plasma neutralization or C4-coated cells are needed." },
        P("B9-07", "HTLA + anti-Jkb", "HTLA reactivity on every cell; an underlying anti-Jkb reacts more strongly.", "A,D", null, "HTLA",
            new StudyAb(StudyAb.Htla, AbClass.IgG, "1+", "w+"), G("Jkb", "3+", "2+")) with
            { KnownLimit = "Expected miss: the HTLA reactivity leaves no nonreactive cell, so anti-Jkb shows only as stronger grades, which the solver does not use without antigen-negative nonreactive cells; neutralization of the HTLA antibody would separate them." },
        P("B9-08", "Daratumumab panreactivity, no DTT run yet", "Myeloma patient on daratumumab; every cell 2+ at AHG, autocontrol negative.",
            "A", null, "AntiCD38|DttDestroyed", Dara()) with
            { KnownLimit = "Without DTT-treated cells the picture alone resembles an antibody to a high-prevalence antigen; with the drug on record the anti-CD38 interference pattern (AntiCD38) is the expected answer (round 3 #30: before, the case expected DttDestroyed, which needs a DTT run), and DTT-treated cells are recommended." },
        P("B9-09", "Daratumumab + anti-Fya, DTT", "Anti-CD38 interference; the DTT-treated panel shows anti-Fya.", "A,A:DTT", null, "DttDestroyed",
            Dara(), G("Fya", "2+", "1+")),
        P("B9-10", "Daratumumab + anti-K, DTT", "Anti-CD38 interference with an underlying anti-K; DTT destroys K.", "C,C:DTT", null, "DttDestroyed",
            Dara(), G("K", "3+")) with
            { KnownLimit = "Expected partial: DTT removes the daratumumab reactivity but also destroys K, so anti-K cannot be named from either run (the DttDestroyed pattern is reported); K-negative units are given empirically." },
    };

    private static StudyArtifact FalseNeg(string run, string cell) => new(run, cell, StudyArtifactKind.FalseNegative);
    private static StudyArtifact CheckCellFailed(string run, string cell) => new(run, cell, StudyArtifactKind.FailedCheckCell);
    private static StudyArtifact FalsePos(string run, string cell, string grade = "1+") => new(run, cell, StudyArtifactKind.FalsePositive, grade);
    /// <summary>A weak IgG antibody seen only by PEG or gel (run tokens "A@PEG", "D@Gel").</summary>
    private static StudyAb EnhancedOnly(string ag, string homo, string? het = null) => new(ag, AbClass.IgG, homo, het, EnhancedOnly: true);
    private static StudyAb Roul(string grade = "2+") => new(StudyAb.Rouleaux, AbClass.IgM, grade);

    /// <summary>
    /// Batch 10 (round 3 #30): cases that exercise the round-3 logic the earlier batches cannot reach.
    /// <list type="bullet">
    /// <item>B10-01 to B10-08: a false-negative rule-out of a present antibody, which the rule-out
    /// reconsideration (#1) should question: a failed check cell, a single-dose (FY*Null) cell, an expired lot,
    /// tube versus PEG or gel (#2), a clerical zero, and a weak batch (B10-32).</item>
    /// <item>B10-09 to B10-11: negative controls with the same reduced-quality cells but no false negative;
    /// reconsideration must not fire.</item>
    /// <item>B10-12 to B10-16: masked combinations with additive strength (#10, #11): E under c, Cw under e,
    /// C under e, K under c. B10-17 and B10-18: single antibodies with the additive model on (controls).</item>
    /// <item>B10-19 to B10-21: rouleaux (#24), alone and with an alloantibody; B10-22: a random false positive.</item>
    /// <item>B10-23 to B10-25: anti-D within the RhIG window (#26), passive and immune.</item>
    /// <item>B10-26 to B10-28: daratumumab (#25) with anti-K and no DTT, with DTT, and with no drug on record.</item>
    /// <item>B10-29 and B10-30: allogeneic adsorption with a phenotyped adsorbing cell (#27).</item>
    /// <item>B10-31 and B10-32: weak batches (#9). B10-33: an antibody in the history that is now absent.</item>
    /// </list>
    /// The antibody shares follow the literature weighting of the random batches (anti-E, anti-K, anti-c,
    /// Kidd and Duffy most often). Lewis antibodies with the patient's secretor status are not included:
    /// neither the specimen nor the analysis records secretor status.
    /// </summary>
    public static readonly StudyScenario[] Batch10 =
    {
        S("B10-01", "Anti-Jka, rule-out cell with a failed check cell",
            "Transfused patient; panel A cell 4 (Jk(a+b-)) read 0 at AHG and its check cell did not react (inadequate washing).",
            "A", G("Jka", "2+", "1+")) with { Artifacts = new[] { CheckCellFailed("A", "4") } },
        S("B10-02", "Anti-Fyb, Fy(a-b+) cell with a silent FY allele",
            "Weak anti-Fyb; cell 10 types Fy(a-b+) but carries FY*B/FY*Null (one dose, common in donors of African ancestry) and was nonreactive.",
            "A", G("Fyb", "1+", "w+")) with { Artifacts = new[] { FalseNeg("A", "10") } },
        S("B10-03", "Anti-Jkb on an expired panel lot",
            "Weak anti-Jkb; the panel AX lot was 12 days past expiry and its Jk(a-b+) cell 7 had lost enough Jkb to read 0; fresh panel B reacts.",
            "AX,B", G("Jkb", "1+", "w+")) with { Artifacts = new[] { FalseNeg("AX", "7") } },
        S("B10-04", "Anti-E by PEG only, ruled out on a tube panel",
            "Weak anti-E reacting only by PEG-IAT on panel A; panel B was read by LISS tube AHG only and its E+ cells, R2R2 cell 3 among them, were nonreactive.",
            "A@PEG,B", EnhancedOnly("E", "2+", "1+")),
        S("B10-05", "Anti-K by gel only, KK cell nonreactive by tube",
            "Weak anti-K seen in gel on panel D; panel C was read by tube AHG only, so its K+k- cell 11 was nonreactive.",
            "D@Gel,C", EnhancedOnly("K", "2+")),
        S("B10-06", "Anti-c, one c+ cell recorded as negative",
            "R1R1 patient with anti-c; cell 7 was recorded 0 (tube not inoculated, a clerical error), its check cell reacting.",
            "A", G("c", "3+", "2+")) with { Artifacts = new[] { FalseNeg("A", "7") } },
        S("B10-07", "Anti-Fya, failed check cell on the second panel",
            "Anti-Fya on panels A and C; panel C cell 6 (Fy(a+b-)) read 0 with a nonreactive check cell.",
            "A,C", G("Fya", "2+", "1+")) with { Artifacts = new[] { CheckCellFailed("C", "6") } },
        S("B10-08", "Anti-S, S+s- cell with a failed check cell",
            "Anti-S on panels A and B; panel A cell 6 (S+s-) read 0 with a nonreactive check cell.",
            "A,B", G("S", "2+", "1+")) with { Artifacts = new[] { CheckCellFailed("A", "6") } },
        S("B10-09", "Anti-Fya; a true-negative cell with a failed check cell (control)",
            "Anti-Fya; Fy(a-) cell 4 is truly nonreactive but its check cell failed. Its rule-outs are of reduced quality and must not be questioned.",
            "A", G("Fya", "2+", "1+")) with { Artifacts = new[] { CheckCellFailed("A", "4") }, Absent = new[] { "anti-Jka", "anti-e", "anti-Fyb" } },
        S("B10-10", "Anti-K tested by PEG and by tube (control)",
            "IgG anti-K reacting by both methods: panel A by PEG and tube, panel C by tube. No method mismatch.",
            "A@PEG,C", G("K", "3+")) with { Absent = new[] { "anti-E", "anti-Jkb" } },
        S("B10-11", "Anti-c on an expired lot (control)",
            "Anti-c tested only on the expired panel AX lot: every rule-out is of reduced quality, but none is a false negative.",
            "AX", G("c", "3+", "2+")) with { Absent = new[] { "anti-Jka", "anti-Fya", "anti-S" } },
        S("B10-12", "Anti-c + anti-E, additive strength (E under c)",
            "R1R1 patient; every E+ cell is also c+, and cells with both antigens react a grade stronger.",
            "A", G("c", "2+", "1+"), G("E", "2+", "1+")) with { Additive = true },
        S("B10-13", "Anti-e + anti-Cw, additive strength (Cw under e)",
            "R2R2 patient with anti-e and anti-Cw; the R1wR1 cells (A1, B1) are e+ as well and react a grade stronger.",
            "A,B", G("e", "2+", "1+"), G("Cw", "1+")) with
            {
                Additive = true,
                KnownLimit = "Expected partial at best: the two Cw+ cells are both e+, so anti-Cw can be suspected (from the strength excess) but not identified without Cw+ e- cells.",
            },
        S("B10-14", "Anti-C + anti-e, additive strength (C under e)",
            "R2R2 patient with anti-C and anti-e; every C+ cell is e+ as well.",
            "A,C", G("C", "2+", "1+"), G("e", "3+", "2+")) with { Additive = true },
        S("B10-15", "Anti-c + anti-K, additive strength (K under c)",
            "R1R1 K- patient; on panel B both K+ cells are c+ and react a grade stronger.",
            "B", G("c", "2+", "1+"), G("K", "2+")) with
            {
                Additive = true,
                KnownLimit = "Expected partial at best: panel B's two K+ cells are both c+, so anti-K can be suspected but not identified without K+ c- cells.",
            },
        S("B10-16", "Anti-c + weak anti-E, panel D, additive strength",
            "R1R1 patient; a weak anti-E under the anti-c; every E+ cell on panel D is c+.",
            "D", G("c", "2+", "1+"), G("E", "1+", "w+")) with { Additive = true },
        S("B10-17", "Anti-c alone, additive model (control)",
            "Single anti-c with the additive strength model on: nothing should be unmasked.",
            "A", G("c", "3+", "2+")) with { Additive = true, Absent = new[] { "anti-E", "anti-K" } },
        S("B10-18", "Anti-e alone, additive model (control)",
            "Single anti-e (R2R2 patient) with the additive strength model on: nothing should be unmasked.",
            "A,C", G("e", "3+", "2+")) with { Additive = true, Absent = new[] { "anti-C", "anti-Cw" } },
        P("B10-19", "Rouleaux, no alloantibody",
            "Multiple myeloma with a high paraprotein: IS and 37 °C reactions on every cell and the autocontrol, AHG nonreactive.",
            "A", null, "Rouleaux", Roul()),
        P("B10-20", "Rouleaux + anti-K",
            "Myeloma patient with rouleaux at IS and 37 °C and an IgG anti-K at AHG.",
            "A,B", null, "Rouleaux", Roul("1+"), G("K", "3+")),
        P("B10-21", "Rouleaux + anti-Fya",
            "Rouleaux at IS and 37 °C with an IgG anti-Fya reacting at AHG on half the cells.",
            "A", null, "Rouleaux", Roul("1+"), G("Fya", "2+", "1+")),
        P("B10-22", "Anti-E with one random false-positive cell",
            "Anti-E on panels A and D; panel D cell 10 (E-) reacts 1+ at AHG once (a dirty tube), and does not repeat.",
            "A,D", null, "PossibleFalsePositive", G("E", "3+", "2+")) with { Artifacts = new[] { FalsePos("D", "10") } },
        P("B10-23", "Passive anti-D, RhIG 3 weeks ago",
            "Pregnant D- woman given antenatal RhIG at 28 weeks, 21 days before this specimen; weak anti-D only.",
            "A,D", null, AntibodyStudyRunner.ProbablyPassiveAntiD, G("D", "w+")) with { RhigDaysAgo = 21 },
        P("B10-24", "Passive anti-D + immune anti-K, RhIG 5 weeks ago",
            "Pregnant D- woman, RhIG 35 days ago; weak anti-D with an immune anti-K that is worked up as usual.",
            "A,C", null, AntibodyStudyRunner.ProbablyPassiveAntiD, G("D", "1+"), G("K", "3+")) with { RhigDaysAgo = 35 },
        P("B10-25", "Immune anti-D within the RhIG window (control)",
            "D- woman already alloimmunized; RhIG was given 30 days ago, but the anti-D reacts 3+, more than passive anti-D does.",
            "A,D", null, AntibodyStudyRunner.PossiblyPassiveAntiD, G("D", "3+")) with { RhigDaysAgo = 30 },
        P("B10-26", "Daratumumab + anti-K, no DTT run",
            "Myeloma patient on daratumumab; weak panreactivity with stronger reactions on the K+ cells; no DTT run yet.",
            "A", null, "AntiCD38", new StudyAb(StudyAb.Dara, AbClass.IgG, "1+"), G("K", "3+")) with
            {
                Additive = true,
                KnownLimit = "Expected miss or partial: the untreated run is the only one, and DTT would destroy K anyway; anti-K shows only as stronger grades on the K+ cells, so K-negative red cells are given.",
            },
        P("B10-27", "Daratumumab + anti-Jka, DTT on two panels",
            "Myeloma patient on daratumumab; DTT-treated panels A and D show the underlying anti-Jka.",
            "A,A:DTT,D:DTT", null, "AntiCD38|DttDestroyed", Dara(), G("Jka", "2+", "1+")),
        P("B10-28", "Uniform IgG panreactivity, drug history not recorded",
            "Every cell 2+ at AHG, autocontrol and DAT negative; no medication history was available (the patient is in fact on an anti-myeloma antibody).",
            "D", null, "AntiCD38", Dara()) with
            { KnownLimit = "Expected miss: with no anti-CD38 therapy on record and no DTT run the picture is that of an antibody to a high-prevalence antigen; the workup should ask about anti-CD38 therapy." },
        P("B10-29", "Warm autoantibody + anti-Jka, alloadsorbed with a phenotyped cell",
            "WAIHA after transfusion; allogeneic adsorption with R1R1 K- Jk(a-b+) cells removes the autoantibody and leaves the anti-Jka.",
            "A,A:AlloAdsorb,D:AlloAdsorb", null, "Autoantibody", Waa(), G("Jka", "2+", "1+")) with
            { AdsorbingPhenotype = "R1R1 K- Jk(a-b+) Fy(a+b+) S-s+" },
        P("B10-30", "Warm autoantibody + anti-E + anti-K, alloadsorbed with R1R1 K- cells",
            "WAIHA; the R1R1 K- adsorbing cells lack E and K, so both alloantibodies remain in the adsorbed aliquot.",
            "A,A:AlloAdsorb,C:AlloAdsorb", null, "Autoantibody", Waa(), G("E", "3+", "2+"), G("K", "3+")) with
            { AdsorbingPhenotype = "R1R1 K- Jk(a+b+) Fy(a+b+) S+s+" },
        S("B10-31", "Weak batch: anti-Fya + anti-Jkb",
            "Weak reactions throughout (w+ to 1+); the anti-Jkb reacts only with Jk(a-b+) cells.",
            "A,C", G("Fya", "1+", "w+"), G("Jkb", "w+", "0")),
        S("B10-32", "Weak batch: anti-Jkb with a Jk(a-b+) cell read 0",
            "Weak anti-Jkb (1+ homozygous, w+ heterozygous); panel D cell 13 (Jk(a-b+)) read 0 although it should react.",
            "A,D", G("Jkb", "1+", "w+")) with { Artifacts = new[] { FalseNeg("D", "13") } },
        S("B10-33", "History of anti-Jka, now undetectable",
            "Anti-Jka identified two years ago (evanescent); every cell is now nonreactive. Jk(a-) units are still given, but no antibody is detectable today.",
            "A,D") with { History = "anti-Jka", Absent = new[] { "anti-Jka" } },
    };

    public static IReadOnlyList<StudyScenario> All => Batch1.Concat(Batch2).Concat(Batch3).Concat(Batch4).Concat(Batch5).Concat(Batch6).Concat(Batch7).Concat(Batch8).Concat(Batch9).Concat(Batch10).ToList();
}

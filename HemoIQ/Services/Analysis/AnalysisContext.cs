using HemoIQ.Data;
using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Everything one analysis run reads and produces, passed explicitly from stage to stage.
/// Inputs (specimen, reactions, runs, panels and cells, rules, settings) are set by
/// <see cref="InputAssemblyStage"/>; each later stage adds its outputs here. Tests can build a
/// context by hand with <see cref="AddPanel"/> and run a single stage without a database.
/// </summary>
public sealed class AnalysisContext
{
    private readonly Dictionary<int, List<PanelCell>> _panelCells = new();
    private readonly Dictionary<int, Dictionary<string, PanelCell>> _cellsByNumber = new();
    private readonly Dictionary<int, string> _panelNames = new();

    public AnalysisContext(string specimenId, DatabaseService? db = null, bool updateDb = false, LabSettings? settings = null)
    {
        SpecimenId = specimenId;
        Db = db;
        UpdateDb = updateDb;
        // A private copy taken once, before any stage runs: the shared settings object can be changed
        // (Preferences saved, settings reloaded) while the run is in progress, and every stage, the
        // stored snapshot, the explanations and the likelihood scores must see the same values.
        Settings = (settings ?? AppSettings.Current).Clone();
    }

    // ── Inputs ────────────────────────────────────────────────────────────

    public string SpecimenId { get; }
    /// <summary>The database, or null for a hand-built context (stages that need it say so).</summary>
    public DatabaseService? Db { get; }
    /// <summary>True when the run stores its result (rule-outs, suspected list, snapshot).</summary>
    public bool UpdateDb { get; }
    /// <summary>
    /// This run's own copy of the lab settings, taken when the context is created. Stages read only
    /// this; it is never the shared <see cref="AppSettings.Current"/> object.
    /// </summary>
    public LabSettings Settings { get; }
    /// <summary>The specimen's per-analysis identification rule override (round 3 #31), already applied to <see cref="Settings"/>; null when none.</summary>
    public IdentificationRuleOverride? RuleOverride { get; init; }
    /// <summary>The lab-wide identification rule in words when <see cref="RuleOverride"/> is set; null means the rule in <see cref="Settings"/>.</summary>
    public string? LabIdentificationRule { get; init; }

    public List<Reaction> Reactions { get; set; } = new();
    public List<PanelRun> Runs { get; set; } = new();
    /// <summary>Treatment context for each run, keyed by run id.</summary>
    public Dictionary<int, RunContext> Contexts { get; set; } = new();
    /// <summary>Antigens analyzed: known antigens typed on the linked panels.</summary>
    public IReadOnlyList<string> Antigens { get; set; } = Array.Empty<string>();
    /// <summary>Reactions grouped by run id, in reaction order.</summary>
    public Dictionary<int, List<Reaction>> ByRun { get; set; } = new();
    public List<Rule> Rules { get; set; } = new();

    /// <summary>Set by a stage that ends the run early (no reactions); later stages do not run.</summary>
    public bool Halted { get; set; }

    /// <summary>The database, for stages that read more than the assembled inputs.</summary>
    public DatabaseService Database =>
        Db ?? throw new InvalidOperationException("This analysis stage needs a database.");

    // ── Panel data (read once per panel) ──────────────────────────────────

    /// <summary>Supplies a panel's name and cells without a database (tests) or ahead of time.</summary>
    public void AddPanel(int panelId, string name, List<PanelCell> cells)
    {
        _panelNames[panelId] = name;
        _panelCells[panelId] = cells;
        _cellsByNumber.Remove(panelId);
    }

    /// <summary>The panel's cells in stored order.</summary>
    public List<PanelCell> PanelCells(int panelId)
    {
        if (!_panelCells.TryGetValue(panelId, out var cells))
        {
            cells = Database.GetPanelCells(panelId);
            _panelCells[panelId] = cells;
        }
        return cells;
    }

    /// <summary>The panel's cells keyed by cell number.</summary>
    public Dictionary<string, PanelCell> CellsByNumber(int panelId)
    {
        if (!_cellsByNumber.TryGetValue(panelId, out var dict))
        {
            dict = PanelCells(panelId).ToDictionary(c => c.CellNumber);
            _cellsByNumber[panelId] = dict;
        }
        return dict;
    }

    /// <summary>The panel's name, or "Panel {id}" when the panel is missing.</summary>
    public string PanelName(int panelId)
    {
        if (!_panelNames.TryGetValue(panelId, out var name))
        {
            name = Database.GetPanel(panelId)?.Name ?? $"Panel {panelId}";
            _panelNames[panelId] = name;
        }
        return name;
    }

    /// <summary>Distinct panel ids of the runs, in run order.</summary>
    public IEnumerable<int> PanelIds => Contexts.Values.Select(c => c.Run.PanelId).Distinct();

    /// <summary>Cells of every linked panel keyed by cell number, for stages that walk all panels.</summary>
    public Dictionary<int, Dictionary<string, PanelCell>> CellsByNumberByPanel() =>
        PanelIds.ToDictionary(id => id, CellsByNumber);

    /// <summary>Cell lists of every linked panel, for the treatment and separation comparisons.</summary>
    public Dictionary<int, List<PanelCell>> CellListsByPanel() =>
        PanelIds.ToDictionary(id => id, PanelCells);

    /// <summary>Panel names of every linked panel.</summary>
    public Dictionary<int, string> PanelNamesByPanel() =>
        PanelIds.ToDictionary(id => id, PanelName);

    // ── Shared evidence gates ─────────────────────────────────────────────

    /// <summary>Untreated runs that are panreactive beside an adsorbed aliquot of the same panel.</summary>
    public HashSet<int> PanreactiveUntreatedRunIds { get; } = new();

    /// <summary>Sentences naming runs left out of ordinary scores (adsorption, prewarm, panreactive).</summary>
    public HashSet<string> ScoreExclusions { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// True when the run is not ordinary probability and pattern evidence for the antibody:
    /// a panreactive untreated run beside adsorption, a prewarmed run for a cold antibody, or an
    /// adsorbed aliquot expected to remove the antibody. Records the reason in <see cref="ScoreExclusions"/>.
    /// </summary>
    public bool ExcludedFromOrdinaryScores(RunContext ctx, string antibody) =>
        AnalysisRules.ExcludedFromOrdinaryScores(ctx, antibody, PanreactiveUntreatedRunIds, ScoreExclusions);

    // ── Interference (round 3 #23–#25) ─────────────────────────────────────

    /// <summary>
    /// Interference found by <see cref="InterferenceStage"/> before rule-outs: which cells and runs the
    /// rule-out and scoring stages read as not read, and why. Empty until that stage runs.
    /// </summary>
    public InterferenceModel Interference { get; set; } = new();

    /// <summary>Per adsorbed aliquot: removed, expected-to-remain and completeness (round 3 #27), from <see cref="AdsorptionPairingStage"/>.</summary>
    public List<AdsorptionAssessment> AdsorptionAssessments { get; } = new();

    private Dictionary<int, List<Reaction>>? _scoringByRun;

    /// <summary>
    /// The reactions the rule-out, scoring, identification-rule, residual and solver stages read:
    /// <see cref="ByRun"/> with the interference adjustments applied. A set-aside cell has every phase
    /// "NT" (neither reactive nor nonreactive: no conflict and no rule-out); a set-aside run is left out.
    /// The same object as <see cref="ByRun"/> when nothing is set aside. Pattern, treatment and
    /// absorption comparisons keep reading <see cref="ByRun"/>, the reactions as entered.
    /// </summary>
    public Dictionary<int, List<Reaction>> ScoringByRun
    {
        get => _scoringByRun ?? ByRun;
        set => _scoringByRun = value;
    }

    // ── Rule-out outputs ──────────────────────────────────────────────────

    /// <summary>Qualifying nonreactive antigen-positive cells per antibody (dosage rule applied).</summary>
    public Dictionary<string, int> ObservedRuleouts { get; set; } = new();
    public List<GatedRuleout> GatedRuleouts { get; set; } = new();
    public Dictionary<string, List<RuleoutDetail>> DetailedRuleouts { get; set; } = new();
    /// <summary>Nonreactive antigen-positive cells left out only because of dosage.</summary>
    public Dictionary<string, List<RuleoutDetail>> DosageExcluded { get; set; } = new();
    public List<RuleoutEvaluation> RuleoutEvaluations { get; set; } = new();
    /// <summary>Antibodies meeting the rule-out criteria, with their qualifying cell count.</summary>
    public Dictionary<string, int> RuledOut { get; set; } = new();

    // ── Evidence foundations (round 3 #2-5, #9, #21, #22) ─────────────────

    /// <summary>
    /// How firmly each evaluated antibody is excluded (round 3 #3), set by <see cref="RuleoutStage"/>.
    /// Every antibody in <see cref="RuledOut"/> is Excluded or ProbablyExcluded here. Later stages
    /// (solver penalty, rule-out reconsideration) read it through <see cref="RuleoutStrengthOf"/>.
    /// </summary>
    public Dictionary<string, RuleoutStrength> RuleoutStrengths { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The rule-out strength of an antibody; NotExcluded when it has no evaluation.</summary>
    public RuleoutStrength RuleoutStrengthOf(string antibody)
    {
        if (RuleoutStrengths.TryGetValue(antibody, out var s)) return s;
        var key = PatientHistory.AntibodyKey(antibody);
        return key != null && RuleoutStrengths.TryGetValue(key, out s) ? s : RuleoutStrength.NotExcluded;
    }

    /// <summary>The weak-batch assessment (round 3 #9), set by <see cref="RuleoutStage"/>.</summary>
    public WeakReactivityAssessment? WeakReactivity { get; set; }

    /// <summary>The patient typing used in the main score (round 3 #21), keyed by antibody; set by <see cref="CandidateScoringStage"/>.</summary>
    public Dictionary<string, PhenotypeScoreEvidence> PhenotypeEvidence { get; set; } = new(StringComparer.Ordinal);

    private AntibodyPrevalenceModel? _prevalence;

    /// <summary>
    /// The one prevalence prior model of this run (round 3 #22): the embedded table with the lab's
    /// overrides from <see cref="Settings"/>. The solver and the likelihood both read it.
    /// </summary>
    public AntibodyPrevalenceModel Prevalence => _prevalence ??= AntibodyPrevalenceModel.For(Settings);

    private readonly Dictionary<int, Panel?> _panelInfo = new();

    /// <summary>Supplies a panel's lot and expiry without a database (tests).</summary>
    public void AddPanelInfo(Panel panel) => _panelInfo[panel.PanelId] = panel;

    /// <summary>The panel record (lot number, expiry), or null for a hand-built context without one.</summary>
    public Panel? PanelInfo(int panelId)
    {
        if (!_panelInfo.TryGetValue(panelId, out var panel))
        {
            panel = Db?.GetPanel(panelId);
            _panelInfo[panelId] = panel;
        }
        return panel;
    }

    /// <summary>
    /// The donor of a panel cell (round 3 #4), so the same donor tested in several runs or panels
    /// counts once: see <see cref="DonorIdentity.Key"/>.
    /// </summary>
    public string DonorKey(int panelId, PanelCell cell) => DonorIdentity.Key(panelId, PanelInfo(panelId)?.LotNumber, cell);

    // ── Scoring outputs ───────────────────────────────────────────────────

    public Dictionary<string, double> Suspected { get; set; } = new();
    public Dictionary<string, SuspectedStatistics> SuspectedStatistics { get; set; } = new();
    /// <summary>Combined score of every scored antibody, suspected or not (used by ACS).</summary>
    public Dictionary<string, double> AllScores { get; set; } = new();
    public List<ResidualFinding> ResidualFindings { get; set; } = new();
    /// <summary>The multiple-antibody solver's best explaining set, or null when it does not apply.</summary>
    public AntibodySetSolution? AntibodySolution { get; set; }
    public List<PatternMatch> PatternMatches { get; set; } = new();
    public Dictionary<string, SuspectedEvidence> SuspectedEvidence { get; set; } = new();
    public List<AntibodyCombination> Combinations { get; set; } = new();
    public Dictionary<string, Dictionary<string, double>> PhaseProbabilities { get; set; } = new();
    public List<DosageEffect> DosageEffects { get; set; } = new();
    public List<TreatmentInference> TreatmentInferences { get; set; } = new();
    /// <summary>Treated runs with no same-panel untreated run, paired with another panel by antigen profile (keyed by treated run id).</summary>
    public Dictionary<int, CrossPanelTreatmentComparison> CrossPanelComparisons { get; set; } = new();

    // ── Coverage and result ───────────────────────────────────────────────

    public List<string> UntypedClinicallySignificant { get; set; } = new();
    public List<UntypeableSpecificity> UntypeableSpecificities { get; set; } = new();
    public AcsEvaluation Acs { get; set; } = new();

    /// <summary>The result, created by <see cref="ResultAssemblyStage"/> and completed by later stages.</summary>
    public AnalysisResult? Result { get; set; }

    /// <summary>The result, for stages that run after it is assembled.</summary>
    public AnalysisResult RequireResult() =>
        Result ?? throw new InvalidOperationException("The analysis result has not been assembled yet.");

    /// <summary>Transfusion assessment from the patient-history stage (null without a specimen).</summary>
    public TransfusionAssessment? Transfusion { get; set; }

    /// <summary>The stages that ran, in order.</summary>
    public List<AnalysisStageTrace> Trace { get; } = new();

    // ── Round 3 wave 2: shared dosage evidence ───────────────────────────
    // Written by the dosage work (#6, #7), which runs before the solver; read by the solver, the
    // likelihood and rule-out reconsideration. Empty means "no dosage evidence": callers then use
    // the lab's heterozygous false-negative rate (weak-batch rate when a weak batch was found).

    /// <summary>
    /// Per antibody, the probability that a heterozygous antigen-positive cell reads nonreactive although
    /// the antibody is present, as estimated from this panel's dosage evidence (0 to 1).
    /// </summary>
    public Dictionary<string, double> HeterozygousFalseNegativeRates { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Per antibody, true when this panel shows the dosage signature (#6): every reactive antigen-positive
    /// cell homozygous and every nonreactive antigen-positive cell heterozygous.
    /// </summary>
    public Dictionary<string, bool> DosageSignatures { get; } = new(StringComparer.Ordinal);

    /// <summary>The heterozygous false-negative rate for <paramref name="antibody"/>, or <paramref name="fallback"/> without dosage evidence.</summary>
    public double HeterozygousFalseNegativeRate(string antibody, double fallback) =>
        HeterozygousFalseNegativeRates.TryGetValue(antibody, out var rate) ? rate : fallback;

    // ── Round 3 wave 2: preponderance of evidence (#1, #6-#8, #19) ──────

    /// <summary>The dosage evidence per antibody and run group, set by <see cref="DosageEvidenceStage"/>.</summary>
    public List<DosageAssessment> DosageAssessments { get; } = new();

    /// <summary>True when the dosage signature (#6) holds for <paramref name="antibody"/>.</summary>
    public bool HasDosageSignature(string antibody) =>
        DosageSignatures.TryGetValue(antibody, out var signature) && signature;

    private Dictionary<string, List<EnzymeEnhancementObservation>>? _enzymeEnhancements;

    /// <summary>
    /// The enzyme comparisons of an enzyme-enhanced antigen (#8), computed once per antigen on first use
    /// (<see cref="EnzymeEnhancementEvidence"/>). Empty for an antigen without ficin or papain testing.
    /// </summary>
    public List<EnzymeEnhancementObservation> EnzymeEnhancementsFor(string antigen)
    {
        _enzymeEnhancements ??= new Dictionary<string, List<EnzymeEnhancementObservation>>(StringComparer.Ordinal);
        if (!_enzymeEnhancements.TryGetValue(antigen, out var list))
        {
            list = EnzymeEnhancementEvidence.Find(this, antigen);
            _enzymeEnhancements[antigen] = list;
        }
        return list;
    }

    /// <summary>
    /// Ruled-out antibodies the evidence strongly favours (#1), keyed by antibody, set by
    /// <see cref="RuleoutReconsiderationStage"/>. They stay in <see cref="RuledOut"/>.
    /// </summary>
    public Dictionary<string, ReconsideredRuleout> ReconsideredRuleouts { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// True when <paramref name="antibody"/> is ruled out and not reconsidered (#1): the stages that
    /// skip ruled-out antibodies (residual search, pattern matching, selected cells) treat a
    /// reconsidered rule-out as a suspect.
    /// </summary>
    public bool SkipsAsRuledOut(string antibody) =>
        RuledOut.ContainsKey(antibody) && !ReconsideredRuleouts.ContainsKey(antibody);
}

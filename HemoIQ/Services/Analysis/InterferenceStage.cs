using System.Globalization;
using System.Text.RegularExpressions;
using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// The interference adjustment model (round 3 #23): which runs, and which cells on a run, the
/// rule-out and scoring stages read as not read because an interfering reactivity explains them.
/// <list type="bullet">
/// <item><b>Cell set aside:</b> every phase reads "NT", so the cell is neither reactive (no conflict for
/// antigen-negative antibodies) nor nonreactive (no rule-out). Cold autoantibody (IS/RT-only cells)
/// and HTLA (weak IAT-only cells).</item>
/// <item><b>Phases set aside:</b> only the named phases read "NT" and the rest are read as entered. Rouleaux
/// sets aside the readings before washing (IS, 37 °C, RT), keeping the AHG reading for IgG antibodies.</item>
/// <item><b>Run set aside:</b> the whole run is left out (an untreated run whose anti-CD38
/// panreactivity a DTT-treated run of the same panel resolves; the DTT run is scored instead).</item>
/// </list>
/// Only the scoring view (<see cref="AnalysisContext.ScoringByRun"/>) changes; the reactions as entered
/// stay in <see cref="AnalysisContext.ByRun"/> for the pattern, treatment and absorption comparisons.
/// </summary>
public sealed class InterferenceModel
{
    private readonly HashSet<int> _runsSetAside = new();
    private readonly Dictionary<int, HashSet<string>> _cellsSetAside = new();
    private readonly Dictionary<int, Dictionary<string, HashSet<string>>> _phasesSetAside = new();

    /// <summary>Every picture found, applied or not, in the order found.</summary>
    public List<InterferenceAdjustment> Adjustments { get; } = new();

    /// <summary>Pattern notes for the stage-20 report (anti-CD38, rouleaux, and cold or HTLA pictures the classifier missed).</summary>
    public List<ReactionPatternNote> PatternNotes { get; } = new();

    /// <summary>
    /// Untreated runs with an anti-CD38 picture while anti-CD38 therapy is recorded. On these runs the HTLA picture is
    /// not looked for and the classifier's HTLA note gives way to the anti-CD38 note (the drug explains weak IAT panreactivity).
    /// </summary>
    public HashSet<int> AntiCd38TherapyRunIds { get; } = new();

    /// <summary>
    /// Run labels with uniform IAT-only panreactivity, a nonreactive autocontrol and a negative or weak DAT, with no
    /// anti-CD38 therapy recorded and no DTT run: reported as a question in the workup, never as anti-CD38.
    /// </summary>
    public List<string> UnrecordedAntiCd38Pictures { get; } = new();

    /// <summary>True when no adjustment is applied, so the scoring view equals the reactions as entered.</summary>
    public bool NothingSetAside => _runsSetAside.Count == 0 && _cellsSetAside.Count == 0 && _phasesSetAside.Count == 0;

    /// <summary>
    /// The phases read as not read on one cell when only some phases are set aside (rouleaux: the readings before
    /// washing); empty when none are, or when the whole cell is (see <see cref="CellSetAside"/>).
    /// </summary>
    public IReadOnlyCollection<string> PhasesSetAside(int runId, string cellNumber) =>
        _phasesSetAside.TryGetValue(runId, out var cells) && cells.TryGetValue(cellNumber, out var phases)
            ? phases
            : Array.Empty<string>();

    /// <summary>True when the rule-out and scoring stages leave the whole run out.</summary>
    public bool RunSetAside(int runId) => _runsSetAside.Contains(runId);

    /// <summary>True when the cell on the run is read as not read (the whole run, or the cell itself).</summary>
    public bool CellSetAside(int runId, string cellNumber) =>
        _runsSetAside.Contains(runId)
        || (_cellsSetAside.TryGetValue(runId, out var cells) && cells.Contains(cellNumber));

    /// <summary>Records an adjustment, and applies it to the scoring view when <see cref="InterferenceAdjustment.Applied"/>.</summary>
    public void Add(InterferenceAdjustment adjustment)
    {
        Adjustments.Add(adjustment);
        if (!adjustment.Applied) return;
        if (adjustment.WholeRun)
        {
            _runsSetAside.Add(adjustment.RunId);
            return;
        }
        if (adjustment.SetAsidePhases.Count > 0)
        {
            if (!_phasesSetAside.TryGetValue(adjustment.RunId, out var byCell))
            {
                byCell = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                _phasesSetAside[adjustment.RunId] = byCell;
            }
            foreach (var cell in adjustment.SetAsideCells)
            {
                if (!byCell.TryGetValue(cell, out var phases))
                {
                    phases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    byCell[cell] = phases;
                }
                phases.UnionWith(adjustment.SetAsidePhases);
            }
            return;
        }
        if (!_cellsSetAside.TryGetValue(adjustment.RunId, out var cells))
        {
            cells = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _cellsSetAside[adjustment.RunId] = cells;
        }
        foreach (var cell in adjustment.SetAsideCells) cells.Add(cell);
    }

    /// <summary>
    /// The scoring view of <paramref name="byRun"/>: set-aside runs left out, set-aside cells replaced by
    /// a copy with every phase "NT". Returns <paramref name="byRun"/> itself when nothing is set aside.
    /// </summary>
    public Dictionary<int, List<Reaction>> Apply(Dictionary<int, List<Reaction>> byRun)
    {
        if (NothingSetAside) return byRun;
        var view = new Dictionary<int, List<Reaction>>();
        foreach (var (runId, reactions) in byRun)
        {
            if (_runsSetAside.Contains(runId)) continue;
            _cellsSetAside.TryGetValue(runId, out var cells);
            _phasesSetAside.TryGetValue(runId, out var phasesByCell);
            if (cells == null && phasesByCell == null)
            {
                view[runId] = reactions;
                continue;
            }
            view[runId] = reactions.Select(r =>
                cells != null && cells.Contains(r.CellNumber) ? NotRead(r)
                : phasesByCell != null && phasesByCell.TryGetValue(r.CellNumber, out var phases) ? NotRead(r, phases)
                : r).ToList();
        }
        return view;
    }

    /// <summary>A copy of the reaction with the named phases "NT" and every other phase as entered.</summary>
    public static Reaction NotRead(Reaction r, IReadOnlyCollection<string> phases)
    {
        bool Hidden(string phase) => phases.Contains(phase, StringComparer.OrdinalIgnoreCase);
        var copy = NotRead(r);
        copy.IS = Hidden("IS") ? ReactionGrade.NotTested : r.IS;
        copy.C37 = Hidden("C37") ? ReactionGrade.NotTested : r.C37;
        copy.AHG = Hidden("AHG") ? ReactionGrade.NotTested : r.AHG;
        copy.ExtraPhases = r.ExtraPhases.ToDictionary(kv => kv.Key, kv => Hidden(kv.Key) ? ReactionGrade.NotTested : kv.Value,
            StringComparer.OrdinalIgnoreCase);
        return copy;
    }

    /// <summary>A copy of the reaction with every phase "NT" (the check cell is kept).</summary>
    public static Reaction NotRead(Reaction r) => new()
    {
        ReactionId = r.ReactionId,
        RunId = r.RunId,
        SpecimenId = r.SpecimenId,
        PanelId = r.PanelId,
        CellTreatment = r.CellTreatment,
        SerumTreatment = r.SerumTreatment,
        CellNumber = r.CellNumber,
        IS = ReactionGrade.NotTested,
        C37 = ReactionGrade.NotTested,
        AHG = ReactionGrade.NotTested,
        CC = r.CC,
        ExtraPhases = r.ExtraPhases.ToDictionary(kv => kv.Key, _ => ReactionGrade.NotTested, StringComparer.OrdinalIgnoreCase),
    };
}

/// <summary>
/// Stage 3. Runs after AdsorptionPairing and before RuleOut (round 3 #23–#25). Interference before rule-outs and scoring. Looks at each run that is not
/// an adsorbed aliquot for four pictures and publishes the <see cref="InterferenceModel"/> and the scoring
/// view (<see cref="AnalysisContext.ScoringByRun"/>) that the rule-out and scoring stages read:
/// <list type="bullet">
/// <item><b>Cold autoantibody:</b> at least <see cref="PictureShare"/> of the cells react at IS/RT and the
/// autocontrol does too; the cells that react only at IS/RT are set aside.</item>
/// <item><b>Rouleaux:</b> at least <see cref="PictureShare"/> of the cells and the autocontrol react at 37 °C (not
/// weaker than at IS/RT), the autocontrol is AHG-nonreactive, the DAT is not positive and AHG reactivity is on only
/// part of the panel; the IS/RT/37 °C readings are set aside (AHG kept) and saline replacement is recommended.</item>
/// <item><b>HTLA:</b> every cell reacts at IAT, at least <see cref="MinHtlaWeakCells"/> only weakly (w+ to 1+),
/// the autocontrol is nonreactive and the DAT is not positive; the weak IAT-only cells are set aside, so an
/// antibody that reacts more strongly (anti-Jkb under an HTLA antibody) is scored on its own cells.</item>
/// <item><b>Anti-CD38:</b> an untreated run uniformly panreactive at IAT, autocontrol nonreactive, DAT negative
/// or weak; with a DTT-treated run of the same panel that is not panreactive, the untreated run is set aside
/// and only the DTT run is scored. Antibodies to DTT-sensitive antigens (anti-K) get a K-negative strategy.</item>
/// </list>
/// Each adjustment has a Preferences switch; switched off, the picture is still reported. Nothing here
/// identifies or rules out an antibody: a set-aside cell gives no rule-out.
/// </summary>
public sealed class InterferenceStage : IAnalysisStage
{
    /// <summary>Share of evaluated cells that must show a cold, rouleaux or anti-CD38 picture (4 in 5).</summary>
    public const double PictureShare = 0.8;
    /// <summary>Fewest evaluated cells on a run before a picture is looked for.</summary>
    public const int MinEvaluatedCells = 4;
    /// <summary>Fewest weak IAT-only cells for the HTLA picture.</summary>
    public const int MinHtlaWeakCells = 3;
    /// <summary>Strongest IAT grade read as an HTLA-like weak reaction (1+).</summary>
    public const double HtlaMaxStrength = 1;
    /// <summary>Largest spread of IAT grades (strongest minus weakest) still read as uniform anti-CD38 panreactivity.</summary>
    public const double AntiCd38MaxGradeSpread = 1;
    /// <summary>Strongest DAT grade still read as "negative or weak" for anti-CD38 (1+).</summary>
    public const double AntiCd38MaxDatStrength = 1;
    /// <summary>
    /// With anti-CD38 therapy recorded and IAT grades that are not uniform, more than this share of the cells must
    /// react within one grade of the modal grade (the drug's baseline); the rest may react more strongly.
    /// </summary>
    public const double AntiCd38MinBaselineShare = 0.5;

    private static readonly Regex AntiCd38Mention = new(
        @"daratumumab|isatuximab|anti-?\s*CD38|darzalex|sarclisa",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public string Name => "Interference";

    public string Execute(AnalysisContext context)
    {
        var specimen = context.Db?.GetSpecimen(context.SpecimenId);
        var dat = specimen?.Dat ?? new DatProfile();
        var medication = AntiCd38Recorded(context, specimen);
        context.Interference = Detect(context, dat, medication);
        context.ScoringByRun = context.Interference.Apply(context.ByRun);
        foreach (var a in context.Interference.Adjustments.Where(a => a.Applied))
            context.ScoreExclusions.Add(a.Explanation);
        var found = context.Interference.Adjustments;
        return found.Count == 0
            ? "no interference picture"
            : string.Join(", ", found.Select(a =>
                $"{a.Kind} on {a.RunLabel}{(a.Applied ? a.WholeRun ? " (run set aside)" : a.SetAsidePhases.Count > 0 ? $" ({string.Join("/", a.SetAsidePhases)} on {a.SetAsideCells.Count} cell(s) set aside)" : $" ({a.SetAsideCells.Count} cell(s) set aside)" : " (reported only)")}"));
    }

    /// <summary>The medication on file or the specimen's notes, as a short phrase, when anti-CD38 therapy is recorded; else null.</summary>
    private static string? AntiCd38Recorded(AnalysisContext context, Specimen? specimen)
    {
        if (specimen == null) return null;
        if (!string.IsNullOrWhiteSpace(specimen.Mrn) && context.Db?.GetPatientMedication(specimen.Mrn) is { AntiCd38: true } med)
            return $"anti-CD38 therapy is recorded for the patient ({(string.IsNullOrWhiteSpace(med.Drug) ? "drug not named" : med.Drug)})";
        if (specimen.Notes is { } notes && AntiCd38Mention.Match(notes) is { Success: true } m)
            return $"the specimen notes mention {m.Value}";
        return null;
    }

    /// <summary>Finds every picture on the context's runs (tests call this with a hand-built context).</summary>
    public static InterferenceModel Detect(AnalysisContext context, DatProfile dat, string? antiCd38Medication)
    {
        var model = new InterferenceModel();
        var settings = context.Settings;
        // Anti-CD38 first: with the therapy recorded, the drug explains weak IAT panreactivity, so HTLA is not looked for on that run.
        var antiCd38 = new InterferenceModel();
        AntiCd38(context, antiCd38, dat, antiCd38Medication);
        model.AntiCd38TherapyRunIds.UnionWith(antiCd38.AntiCd38TherapyRunIds);
        foreach (var (runId, reactions) in context.ByRun.OrderBy(kv => kv.Key))
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
            if (AnalysisRules.IsAdsorptionRun(ctx)) continue;
            var cells = reactions.Where(r => !IsAc(r.CellNumber)).Select(r => Read(ctx, r)).Where(c => c.Entered).ToList();
            if (cells.Count < MinEvaluatedCells) continue;
            var acRxn = reactions.FirstOrDefault(r => IsAc(r.CellNumber));
            CellRead? ac = acRxn == null ? null : Read(ctx, acRxn) is { Entered: true } a ? a : null;

            if (Rouleaux(ctx, reactions, cells, ac, dat, settings.InterferenceSetAsideRouleaux) is { } rouleaux)
                AddWithNote(model, rouleaux, InterferenceKind.Rouleaux, cells.Count);
            else if (Cold(ctx, cells, ac, settings.InterferenceSetAsideCold) is { } cold)
                AddWithNote(model, cold, ReactionPatternClassifier.Cold, cells.Count);
            if (!model.AntiCd38TherapyRunIds.Contains(runId)
                && Htla(context, ctx, cells, ac, dat, settings.InterferenceSetAsideHtla) is { } htla)
                AddWithNote(model, htla, ReactionPatternClassifier.Htla, cells.Count);
        }
        foreach (var adjustment in antiCd38.Adjustments) model.Add(adjustment);
        model.PatternNotes.AddRange(antiCd38.PatternNotes);
        model.UnrecordedAntiCd38Pictures.AddRange(antiCd38.UnrecordedAntiCd38Pictures);
        return model;
    }

    // ── Cell readings ────────────────────────────────────────────────────

    /// <summary>One cell's reading on a run, phase by phase (interpretable phases only).</summary>
    internal sealed record CellRead(
        string CellNumber, bool Entered, bool Cold, bool C37, bool Iat, double IatStrength,
        bool AhgReadNegative, bool OtherPhase, double ColdStrength = 0, double C37Strength = 0)
    {
        /// <summary>
        /// The 37 °C reaction is at least as strong as the strongest cold reading (IS, RT or another pre-wash
        /// phase such as 4 °C). Rouleaux builds up with incubation in the patient's serum; a cold autoantibody
        /// is strongest cold and weakens at 37 °C.
        /// </summary>
        public bool NotWeakerAt37 => C37 && C37Strength >= ColdStrength;
        public bool AnyReactive => Cold || C37 || Iat || OtherPhase;
        public bool ColdOnly => Cold && !C37 && !Iat && !OtherPhase;
        public bool ColdOr37Only => (Cold || C37) && !Iat && !OtherPhase && AhgReadNegative;
        public bool WeakIatOnly => Iat && IatStrength > 0 && IatStrength <= HtlaMaxStrength && !Cold && !C37 && !OtherPhase;
    }

    internal static CellRead Read(RunContext ctx, Reaction rxn)
    {
        var o = ReactionPatternClassifier.Observe(rxn, ctx);
        bool Positive(string phase, string? value) => ctx.IsPhaseInterpretable(phase) && ReactionGrade.IsPositive(value);
        var c37 = Positive("C37", rxn.C37);
        var other = rxn.ExtraPhases.Any(kv =>
            !ExtraPhaseParser.IsDilution(kv.Key) && !ExtraPhaseParser.IsIatLike(kv.Key)
            && !string.Equals(kv.Key, "RT", StringComparison.OrdinalIgnoreCase) && Positive(kv.Key, kv.Value));
        var ahgNegative = ctx.IsPhaseInterpretable("AHG") && ReactionGrade.IsNegative(rxn.AHG);
        double StrengthAt(string phase, string? value) => Positive(phase, value) ? ReactionGrade.Strength(value) : 0;
        var coldStrength = PreWashPhases(rxn).Where(p => p != "C37")
            .Select(p => StrengthAt(p, PhaseValue(rxn, p))).DefaultIfEmpty(0).Max();
        return new CellRead(rxn.CellNumber, o.Evaluated, o.ColdPhaseReactive, c37, o.IatPhaseReactive, o.IatStrength,
            ahgNegative, other, coldStrength, StrengthAt("C37", rxn.C37));
    }

    /// <summary>
    /// The phases read before the cells are washed for AHG: IS, 37 °C, and every extra phase that is not an IAT
    /// method or a titer dilution (RT, 4 °C). Rouleaux affects these readings only.
    /// </summary>
    internal static IEnumerable<string> PreWashPhases(Reaction rxn) =>
        new[] { "IS", "C37" }.Concat(rxn.ExtraPhases.Keys.Where(k => !ExtraPhaseParser.IsDilution(k) && !ExtraPhaseParser.IsIatLike(k)));

    private static string? PhaseValue(Reaction rxn, string phase) => phase switch
    {
        "IS" => rxn.IS,
        "C37" => rxn.C37,
        "AHG" => rxn.AHG,
        _ => rxn.ExtraPhases.TryGetValue(phase, out var v) ? v : null,
    };

    private static bool AtLeastShare(int n, int total) => total > 0 && n >= Math.Ceiling(total * PictureShare - 1e-9);

    // ── Pictures ─────────────────────────────────────────────────────────

    /// <summary>
    /// Rouleaux (round 3 #24), read on the picture before washing, whatever the AHG result:
    /// <list type="bullet">
    /// <item>the autocontrol reacts at 37 °C, not weaker than at IS/RT, and is nonreactive at AHG;</item>
    /// <item>at least <see cref="PictureShare"/> of the cells react at 37 °C, most of them not weaker than at IS/RT;</item>
    /// <item>AHG reactivity on only part of the panel (fewer than <see cref="PictureShare"/> of the cells), so an IgG
    /// alloantibody (anti-Fya on half the cells) may sit under it.</item>
    /// </list>
    /// Discriminators: a <b>cold autoantibody</b> is strongest at IS/RT or 4 °C and weakens at 37 °C (the "not weaker at
    /// 37 °C" test; the cold rule then applies); a <b>warm autoantibody</b> makes the autocontrol react at AHG or the DAT
    /// positive (both exclude rouleaux here). Only the readings before washing (IS, 37 °C, RT and other non-IAT phases)
    /// are set aside, on the cells and autocontrol that react before AHG; the AHG reading after washing stays valid for
    /// IgG antibodies, so their rule-outs and reactions are kept.
    /// </summary>
    private static InterferenceAdjustment? Rouleaux(
        RunContext ctx, List<Reaction> reactions, List<CellRead> cells, CellRead? ac, DatProfile dat, bool apply)
    {
        // Rouleaux comes from the serum, so the patient's own cells show it too: without a reactive
        // autocontrol, IS and 37 °C reactions on most cells are more likely a cold alloantibody (anti-P1, anti-M).
        if (ac is not { NotWeakerAt37: true, Iat: false, AhgReadNegative: true, OtherPhase: false }) return null;
        // A positive DAT with a reactive autocontrol is the warm-autoantibody picture.
        if (dat.IsPositive) return null;
        var at37 = cells.Where(c => c.C37).ToList();
        if (!AtLeastShare(at37.Count, cells.Count)) return null;
        // Cold autoantibody: the cells react more strongly cold than at 37 °C.
        if (at37.Count(c => c.NotWeakerAt37) * 2 < at37.Count) return null;
        // AHG reactivity on almost every cell is panreactive IgG, not rouleaux with an alloantibody.
        var ahgReactive = cells.Count(c => c.Iat);
        if (AtLeastShare(ahgReactive, cells.Count)) return null;
        var setAside = cells.Where(c => c.Cold || c.C37).Select(c => c.CellNumber).Append(ac.CellNumber).ToList();
        var label = ctx.Run.DisplayLabel;
        var phases = new[] { "IS", "C37", "RT" }.Concat(reactions.SelectMany(PreWashPhases))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new InterferenceAdjustment
        {
            Kind = InterferenceKind.Rouleaux,
            RunId = ctx.Run.RunId,
            RunLabel = label,
            SetAsideCells = setAside,
            SetAsidePhases = phases,
            Applied = apply,
            Explanation =
                $"{label}: {at37.Count} of {cells.Count} evaluated cells and the autocontrol react at immediate spin and 37 °C, " +
                "the autocontrol is nonreactive at AHG" +
                (ahgReactive == 0 ? " and so are the cells" : $" and only {ahgReactive} cell(s) react at AHG") +
                (dat.IsNegative ? ", the DAT is negative" : "") +
                ", which resembles rouleaux (serum protein, for example in myeloma or after IVIG). " +
                (apply
                    ? $"The immediate-spin, room-temperature and 37 °C readings of the {setAside.Count} cell(s) reacting before AHG were set aside; " +
                      "the AHG reading after washing is kept, so IgG antibodies are scored and ruled out on it. "
                    : "The rouleaux adjustment is switched off in Preferences, so these reactions were read as entered. ") +
                "Repeat the immediate-spin and 37 °C readings with saline replacement; true agglutination persists, rouleaux disperses. " +
                "Antibodies that react only at IS or 37 °C (anti-M, anti-N, anti-P1, Lewis) cannot be assessed on these readings. Not a diagnosis.",
        };
    }

    private static InterferenceAdjustment? Cold(RunContext ctx, List<CellRead> cells, CellRead? ac, bool apply)
    {
        // A cold autoantibody reacts with the patient's own cells: without a cold-reactive autocontrol, IS-only
        // reactions on most cells are more likely a cold alloantibody to a common antigen (anti-M, anti-P1).
        if (ac is not { Cold: true }) return null;
        var reactive = cells.Count(c => c.Cold);
        if (!AtLeastShare(reactive, cells.Count)) return null;
        var setAside = cells.Where(c => c.ColdOnly).Select(c => c.CellNumber).ToList();
        if (ac.ColdOnly) setAside.Add(ac.CellNumber);
        if (setAside.Count == 0) return null;
        var label = ctx.Run.DisplayLabel;
        return new InterferenceAdjustment
        {
            Kind = InterferenceKind.ColdAutoantibody,
            RunId = ctx.Run.RunId,
            RunLabel = label,
            SetAsideCells = setAside,
            Applied = apply,
            Explanation =
                $"{label}: {reactive} of {cells.Count} evaluated cells and the autocontrol react at IS/RT, which resembles a cold autoantibody. " +
                (apply
                    ? $"The {setAside.Count} cell(s) reacting only at IS/RT were kept out of the IgG scores and give no rule-out; cells reactive at 37 °C or AHG are read as entered. "
                    : "The cold-autoantibody adjustment is switched off in Preferences, so these reactions were read as entered. ") +
                "Rule out IgG antibodies with prewarmed testing or an IAT method that skips IS/RT; cold-reacting antibodies (anti-M, anti-N, anti-P1, Lewis) " +
                "cannot be assessed on these cells. Not a diagnosis.",
        };
    }

    private static InterferenceAdjustment? Htla(AnalysisContext context, RunContext ctx, List<CellRead> cells, CellRead? ac, DatProfile dat, bool apply)
    {
        // HTLA antibodies leave the autocontrol and DAT negative and react, weakly, with nearly every cell. A panel
        // with any nonreactive cell is left alone: a weak alloantibody then has antigen-negative cells to compare with.
        if (ac is not { AnyReactive: false }) return null;
        if (dat.IsPositive) return null;
        if (cells.Any(c => !c.AnyReactive)) return null;
        var weak = cells.Where(c => c.WeakIatOnly).ToList();
        if (weak.Count < MinHtlaWeakCells) return null;
        // Several alloantibodies together also make every cell react, with heterozygous cells weaker. HTLA is
        // taken only when the weak reactions are the usual reading (at least half the cells), or when the stronger
        // cells share an antigen that every weak cell lacks (HTLA plus one underlying alloantibody).
        if (weak.Count * 2 < cells.Count && !StrongCellsShareAnAntigenTheWeakLack(context, ctx, cells, weak)) return null;
        var label = ctx.Run.DisplayLabel;
        var strong = cells.Count - weak.Count;
        return new InterferenceAdjustment
        {
            Kind = InterferenceKind.Htla,
            RunId = ctx.Run.RunId,
            RunLabel = label,
            SetAsideCells = weak.Select(c => c.CellNumber).ToList(),
            Applied = apply,
            Explanation =
                $"{label}: every evaluated cell reacts at IAT, {weak.Count} of {cells.Count} only weakly (w+ to 1+), with the autocontrol nonreactive" +
                (dat.IsNegative ? " and the DAT negative" : "") + ", which resembles an HTLA (high-titer, low-avidity) antibody. " +
                (apply
                    ? $"Those {weak.Count} weak reactions were set aside: they do not count as conflicts on antigen-negative cells and give no rule-out" +
                      (strong > 0 ? $"; the {strong} more strongly reactive cell(s) are scored as entered, so an underlying antibody can show." : ".") + " "
                    : "The HTLA adjustment is switched off in Preferences, so these reactions were read as entered. ") +
                "Consider titration, plasma neutralization (Ch/Rg, Sda) and rare antigen-negative cells; a weak antibody to a high-prevalence antigen looks the same. Not a diagnosis.",
        };
    }

    private static bool StrongCellsShareAnAntigenTheWeakLack(AnalysisContext context, RunContext ctx, List<CellRead> cells, List<CellRead> weak)
    {
        var byNumber = context.CellsByNumber(ctx.Run.PanelId);
        var weakNumbers = new HashSet<string>(weak.Select(c => c.CellNumber), StringComparer.Ordinal);
        var strongCells = cells.Where(c => !weakNumbers.Contains(c.CellNumber)).ToList();
        if (strongCells.Count == 0) return false;
        foreach (var ag in context.Antigens)
        {
            if (!ctx.TypesAntigen(ag)) continue;
            bool Typed(CellRead c, string value) =>
                byNumber.TryGetValue(c.CellNumber, out var cell) && cell.HasTypedAntigen(ag) && cell.GetAntigen(ag) == value;
            if (strongCells.All(c => Typed(c, "+")) && weak.All(c => Typed(c, "-"))) return true;
        }
        return false;
    }

    private static void AntiCd38(AnalysisContext context, InterferenceModel model, DatProfile dat, string? medication)
    {
        if (DatStrength(dat) > AntiCd38MaxDatStrength) return;
        foreach (var (runId, reactions) in context.ByRun.OrderBy(kv => kv.Key))
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx) || !ctx.Run.IsUntreated) continue;
            var cells = reactions.Where(r => !IsAc(r.CellNumber)).Select(r => Read(ctx, r)).Where(c => c.Entered).ToList();
            if (cells.Count < MinEvaluatedCells) continue;
            var ac = reactions.FirstOrDefault(r => IsAc(r.CellNumber)) is { } acRxn ? Read(ctx, acRxn) : null;
            if (ac is { Entered: true, AnyReactive: true }) continue;
            var iat = cells.Where(c => c.Iat).ToList();
            if (!AtLeastShare(iat.Count, cells.Count)) continue;
            var stronger = new List<CellRead>();
            double? baselineGrade = null;
            if (iat.Max(c => c.IatStrength) - iat.Min(c => c.IatStrength) > AntiCd38MaxGradeSpread)
            {
                // Not uniform. With anti-CD38 therapy recorded, IAT-only panreactivity and a nonreactive autocontrol,
                // the drug gives the baseline and a subset reacting more strongly is a possible alloantibody (anti-K).
                if (medication == null || BaselineWithStrongerSubset(cells, iat, ac) is not { } split) continue;
                baselineGrade = split.Modal;
                stronger = split.Stronger;
            }

            var dttRun = context.Contexts.Values
                .Where(c => c.Run.PanelId == ctx.Run.PanelId && c.Run.CellTreatment == CellTreatment.DTT
                            && c.Run.SerumTreatment == SerumTreatment.None && context.ByRun.ContainsKey(c.Run.RunId))
                .OrderBy(c => c.Run.RunId).FirstOrDefault();
            var resolved = dttRun != null && !AnalysisRules.IsPanreactive(dttRun, context.ByRun[dttRun.Run.RunId], out _, out _);
            var label = ctx.Run.DisplayLabel;
            if (medication == null && !resolved)
            {
                // No therapy on record and no DTT run: the picture is also that of an antibody to a high-prevalence
                // antigen, so nothing is claimed; the workup asks about anti-CD38 therapy and recommends DTT cells.
                if (dttRun == null && ac is { Entered: true, AnyReactive: false } && iat.All(c => !c.Cold && !c.C37 && !c.OtherPhase))
                    model.UnrecordedAntiCd38Pictures.Add(label);
                continue;
            }
            if (medication != null) model.AntiCd38TherapyRunIds.Add(runId);

            var apply = resolved && context.Settings.InterferenceDttScoring;
            var setAsideBaseline = !resolved && stronger.Count > 0;
            var applyBaseline = setAsideBaseline && context.Settings.InterferenceSetAsideAntiCd38Baseline;
            var strongerNumbers = new HashSet<string>(stronger.Select(c => c.CellNumber), StringComparer.OrdinalIgnoreCase);
            var baselineCells = iat.Where(c => !strongerNumbers.Contains(c.CellNumber)).Select(c => c.CellNumber).ToList();
            var kell = KellStrengthEvidence(context, ctx, reactions);
            var picture =
                $"{label}: {iat.Count} of {cells.Count} evaluated cells react at IAT " +
                (baselineGrade is double modal
                    ? $"with a uniform baseline ({baselineCells.Count} cell(s) within one grade of {Grade(modal)}) and {stronger.Count} cell(s) " +
                      $"({string.Join(", ", strongerNumbers)}) reacting more strongly"
                    : "with uniform strength") +
                (ac == null || !ac.Entered ? "" : ", the autocontrol is nonreactive") +
                (dat.IsNegative ? ", the DAT is negative" : dat.IsPositive ? $", the DAT is weak ({dat.Describe()})" : "") +
                (medication != null ? $", and {medication}" : "") + ". ";
            string action;
            if (resolved)
            {
                action = apply
                    ? $"The DTT-treated run ({dttRun!.Run.DisplayLabel}) is not panreactive, so the untreated run was left out of rule-outs and scores " +
                      "and antibodies to DTT-resistant antigens are scored on the DTT run only. "
                    : $"The DTT-treated run ({dttRun!.Run.DisplayLabel}) is not panreactive; the DTT scoring adjustment is switched off in Preferences, so the untreated run was scored as entered. ";
            }
            else
            {
                action = "No DTT-treated run of this panel is on file: test DTT-treated panel cells (or use anti-CD38 neutralization) to look for underlying alloantibodies. ";
            }
            if (setAsideBaseline)
                action += "The stronger reactions are a possible underlying alloantibody, which the anti-CD38 baseline does not explain. " +
                          (applyBaseline
                              ? $"The {baselineCells.Count} baseline reaction(s) were set aside (no conflict, no rule-out), so that antibody is scored on the stronger cells. "
                              : "The anti-CD38 baseline adjustment is switched off in Preferences, so every reaction was read as entered. ");
            var explanation = "Possible anti-CD38 (daratumumab-type) interference. " + picture + action +
                              "Anti-K and other antibodies to DTT-sensitive antigens (k, Kpa, Kpb, Jsa, Jsb, Lua, Lub, Yt, Do) cannot be excluded on DTT-treated cells: " +
                              "give K-negative red cells unless the patient types K+, or exclude anti-K with K+ cells after anti-CD38 neutralization." +
                              kell + " Not a diagnosis.";
            if (resolved)
                model.Add(new InterferenceAdjustment
                {
                    Kind = InterferenceKind.AntiCd38, RunId = runId, RunLabel = label, WholeRun = true, Applied = apply, Explanation = explanation,
                });
            else if (setAsideBaseline)
                model.Add(new InterferenceAdjustment
                {
                    Kind = InterferenceKind.AntiCd38, RunId = runId, RunLabel = label, SetAsideCells = baselineCells,
                    Applied = applyBaseline, Explanation = explanation,
                });
            else model.Adjustments.Add(new InterferenceAdjustment
            {
                Kind = InterferenceKind.AntiCd38, RunId = runId, RunLabel = label, Applied = false, Explanation = explanation,
            });
            model.PatternNotes.Add(new ReactionPatternNote
            {
                Kind = InterferenceKind.AntiCd38,
                MatchingCells = iat.Count,
                EvaluatedCells = cells.Count,
                SupportingCells = iat.Select(c => c.CellNumber).ToList(),
                ConflictingCells = cells.Where(c => !c.Iat).Select(c => c.CellNumber).ToList(),
                EvidenceScore = Math.Round(Math.Min(1, iat.Count / (double)cells.Count * (medication != null ? 1 : 0.8)), 2),
                Explanation = explanation,
            });
        }
    }

    /// <summary>
    /// The anti-CD38 baseline when the IAT grades are not uniform (therapy recorded): every cell reacts at IAT only
    /// (no IS, RT or 37 °C reaction), the autocontrol was tested and is nonreactive, more than
    /// <see cref="AntiCd38MinBaselineShare"/> of the cells react within <see cref="AntiCd38MaxGradeSpread"/> grade of
    /// the modal grade, and every other cell reacts more strongly than that (none weaker). Returns the modal grade
    /// and the stronger cells, or null when the picture does not fit.
    /// </summary>
    internal static (double Modal, List<CellRead> Stronger)? BaselineWithStrongerSubset(
        List<CellRead> cells, List<CellRead> iat, CellRead? ac)
    {
        if (ac is not { Entered: true, AnyReactive: false }) return null;
        if (iat.Count != cells.Count || cells.Any(c => c.Cold || c.C37 || c.OtherPhase)) return null;
        // The most frequent grade; a tie goes to the weaker grade (the drug's baseline is the weaker reading).
        var modal = iat.GroupBy(c => c.IatStrength).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
        var baseline = iat.Count(c => Math.Abs(c.IatStrength - modal) <= AntiCd38MaxGradeSpread);
        if (baseline <= cells.Count * AntiCd38MinBaselineShare) return null;
        var outside = iat.Where(c => Math.Abs(c.IatStrength - modal) > AntiCd38MaxGradeSpread).ToList();
        if (outside.Count == 0 || outside.Any(c => c.IatStrength < modal)) return null;
        return (modal, outside);
    }

    /// <summary>
    /// The workup note for uniform IAT panreactivity with a nonreactive autocontrol and a negative or weak DAT when
    /// no anti-CD38 therapy is recorded and no DTT run resolves it (round 3 #25): the picture fits an antibody to a
    /// high-prevalence antigen as well as anti-CD38 interference, so it asks about the therapy and recommends DTT
    /// cells without claiming anti-CD38. Null when no run shows the picture.
    /// </summary>
    public static string? UnrecordedAntiCd38Note(InterferenceModel model) =>
        model.UnrecordedAntiCd38Pictures.Count == 0
            ? null
            : $"{string.Join(", ", model.UnrecordedAntiCd38Pictures)}: uniform IAT panreactivity with a nonreactive autocontrol and a negative or weak DAT, " +
              "and no anti-CD38 therapy is recorded. This fits an antibody to a high-prevalence antigen, but it is also the picture of anti-CD38 " +
              "(daratumumab, isatuximab) interference: ask whether the patient receives an anti-CD38 antibody. If so, or if the history is unknown, " +
              "test DTT-treated panel cells (or use anti-CD38 neutralization): anti-CD38 reactivity is lost on DTT-treated cells. DTT also destroys " +
              "Kell, Lutheran, Yt, Do and JMH antigens, so an antibody to one of those is not excluded on DTT cells. Evidence for review, not a diagnosis.";

    /// <summary>
    /// For DTT-sensitive antigens on the untreated run: when every reactive antigen-positive cell reacts more
    /// strongly than every antigen-negative cell, a sentence saying the antibody is not excluded. Strength
    /// evidence only; it adds nothing to the suspected list.
    /// </summary>
    private static string KellStrengthEvidence(AnalysisContext context, RunContext ctx, List<Reaction> reactions)
    {
        var cells = context.CellsByNumber(ctx.Run.PanelId);
        var parts = new List<string>();
        foreach (var ag in context.Antigens)
        {
            if (!AntigenTreatmentEffects.IsAntigenDestroyedOnCell(CellTreatment.DTT, ag) || !ctx.TypesAntigen(ag)) continue;
            var pos = new List<double>();
            var neg = new List<double>();
            foreach (var rxn in reactions)
            {
                if (IsAc(rxn.CellNumber) || !cells.TryGetValue(rxn.CellNumber, out var cell) || !cell.HasTypedAntigen(ag)) continue;
                var s = Read(ctx, rxn).IatStrength;
                (cell.GetAntigen(ag) == "+" ? pos : neg).Add(s);
            }
            if (pos.Count < 2 || neg.Count < 2) continue;
            if (pos.Min() > neg.Max())
                parts.Add($"{ag}+ cells react more strongly ({Grade(pos.Min())} or more) than {ag}− cells ({Grade(neg.Max())} or less), " +
                          $"so an underlying anti-{ag} is not excluded");
        }
        return parts.Count == 0 ? string.Empty : " On the untreated run, " + string.Join("; ", parts) + ".";
    }

    private static string Grade(double strength) => strength switch
    {
        <= 0 => "0",
        < 1 => "w+",
        _ => ((int)Math.Round(strength)).ToString(CultureInfo.InvariantCulture) + "+",
    };

    private static double DatStrength(DatProfile dat) =>
        new[] { dat.Polyspecific, dat.IgG }.Where(v => !string.IsNullOrWhiteSpace(v) && !ReactionPatternClassifier.IsDatNegative(v))
            .Select(ReactionGrade.Strength).DefaultIfEmpty(0).Max();

    private static void AddWithNote(InterferenceModel model, InterferenceAdjustment adjustment, string noteKind, int evaluated)
    {
        model.Add(adjustment);
        var cells = adjustment.SetAsideCells.Where(c => !IsAc(c)).ToList();
        model.PatternNotes.Add(new ReactionPatternNote
        {
            Kind = noteKind,
            MatchingCells = cells.Count,
            EvaluatedCells = evaluated,
            SupportingCells = cells,
            EvidenceScore = Math.Round(Math.Clamp(cells.Count / (double)evaluated, 0, 1), 2),
            Explanation = adjustment.Explanation,
        });
    }

    private static bool IsAc(string cellNumber) => string.Equals(cellNumber, "AC", StringComparison.OrdinalIgnoreCase);
}

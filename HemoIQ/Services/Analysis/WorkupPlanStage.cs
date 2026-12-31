using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 26. Turns the evidence into a workup:
/// <list type="bullet">
/// <item>withdraws the Panreactive / HighPrevalence tags when the multiple-antibody solver
/// explains the cells with a small set of common antibodies, and reports cold reactivity on an
/// untreated run that a prewarmed run removes;</item>
/// <item>low-incidence antibodies: one or two reactive cells that carry a low-incidence antigen
/// make the antibody probable, with antigen-positive cells recommended;</item>
/// <item>high-prevalence workup when every cell reacts and the autocontrol is negative: the
/// high-incidence antigens to test, patient typing, rare antigen-negative cells, treatment and
/// reference steps, naming the antibody when the panel or the patient's typing allows;</item>
/// <item>a 3 + 3 gap plan for every candidate short of the rule: how many more cells are needed
/// and which untested panel cells or selected-cell vials supply them;</item>
/// <item>the identification tier of every candidate: possible, probable (needs selected cells)
/// or meets the rule. Nothing is confirmed here; the technologist confirms on Final ID.</item>
/// </list>
/// </summary>
public sealed class WorkupPlanStage : IAnalysisStage
{
    /// <summary>Low-incidence antigens: an antibody to one is usually found on a single reactive cell.</summary>
    public static readonly IReadOnlySet<string> LowIncidenceAntigens = new HashSet<string>(StringComparer.Ordinal)
    {
        "Kpa", "Jsa", "Lua", "Cw", "V", "Wra", "Dia", "Mia", "Vw", "Mur", "Goa", "VS", "Cob",
    };

    /// <summary>Most candidates a gap plan is drawn up for.</summary>
    private const int MaxGapPlans = 4;
    private const int MaxCellsNamed = 4;

    public string Name => "WorkupPlan";

    public string Execute(AnalysisContext context)
    {
        var result = context.RequireResult();
        var refined = RefinePatterns(context, result);
        var inventory = Inventory(context);
        result.WorkupRecommendations = new List<WorkupRecommendation>();
        LowIncidenceWorkup(context, result, inventory);
        HighPrevalenceWorkup(context, result, inventory);
        AssignTiers(context, result);
        result.IdentificationGapPlans = GapPlans(context, result, inventory);
        return $"{result.WorkupRecommendations.Count} workup(s), {result.IdentificationGapPlans.Count} gap plan(s)" +
               (refined.Length > 0 ? "; " + refined : string.Empty);
    }

    // ── Patterns ──────────────────────────────────────────────────────────

    private static string RefinePatterns(AnalysisContext context, AnalysisResult result)
    {
        var done = new List<string>();
        var s = result.AntibodySolution;
        if (s is { Applied: true } && s.ExplainsAll
            && s.Antibodies.All(a => !AntigenConstants.HighPrevalenceAntigens.Contains(a[5..]))
            && result.ReactionPatterns.Any(p => p.Kind is ReactionPatternClassifier.Panreactive or ReactionPatternClassifier.HighPrevalence))
        {
            var pan = result.ReactionPatterns.First(p => p.Kind == ReactionPatternClassifier.Panreactive
                                                         || p.Kind == ReactionPatternClassifier.HighPrevalence);
            result.ReactionPatterns.RemoveAll(p => p.Kind is ReactionPatternClassifier.Panreactive or ReactionPatternClassifier.HighPrevalence);
            s.PanreactiveTagWithdrawn = true;
            result.SpecialReactionNotes.Add(
                $"Not called panreactive: {pan.MatchingCells} of {pan.EvaluatedCells} cells react, but {s.Display} " +
                "explains every reactive cell and the nonreactive cells lack those antigens, so this looks like " +
                (s.Antibodies.Count > 1 ? "a mixture of antibodies" : "one antibody to a common antigen") +
                " rather than an antibody to a high-prevalence antigen. Not a diagnosis.");
            done.Add("panreactive tag withdrawn");
        }

        if (!result.ReactionPatterns.Any(p => p.Kind == ReactionPatternClassifier.Cold))
        {
            foreach (var (runId, rxns) in context.ByRun)
            {
                if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
                if (ctx.Run.SerumTreatment != SerumTreatment.None || ctx.Run.CellTreatment != CellTreatment.None) continue;
                bool prewarmPair = context.Contexts.Values.Any(c => c.Run.SerumTreatment == SerumTreatment.Prewarmed);
                if (!prewarmPair) continue;
                var notes = ReactionPatternClassifier.Classify(rxns.Select(r => ReactionPatternClassifier.Observe(r, ctx)),
                    context.Database.GetSpecimen(context.SpecimenId)?.Dat ?? new DatProfile());
                var cold = notes.FirstOrDefault(n => n.Kind == ReactionPatternClassifier.Cold);
                if (cold == null) continue;
                cold.Explanation = $"{AnalysisRules.RunName(ctx)} (untreated): {cold.Explanation} " +
                                   "The prewarmed run removes this reactivity, as expected of a cold antibody or cold autoantibody.";
                result.ReactionPatterns.Add(cold);
                done.Add("cold reactivity on the untreated run");
                break;
            }
        }
        return string.Join(", ", done);
    }

    // ── Inventory ─────────────────────────────────────────────────────────

    /// <summary>An untested cell that could be tested: a panel cell or a selected-cell vial.</summary>
    private sealed record InventoryCell(string Name, Func<string, bool?> Positive, Func<string, bool> Homozygous);

    private static List<InventoryCell> Inventory(AnalysisContext context)
    {
        var list = new List<InventoryCell>();
        var db = context.Db;
        if (db == null) return list;
        var tested = context.Reactions.Select(r => (r.PanelId, r.CellNumber)).ToHashSet();
        var panels = db.GetActivePanels();
        if (panels.Count == 0) panels = db.GetAllPanels();
        foreach (var panel in panels)
        {
            if (ExpirationStatus.IsExpired(panel.ExpirationDate, DateTime.Today)) continue;
            foreach (var cell in db.GetPanelCells(panel.PanelId))
            {
                if (cell.CellNumber == "AC" || tested.Contains((panel.PanelId, cell.CellNumber))) continue;
                var c = cell;
                list.Add(new InventoryCell($"{panel.Name} cell {cell.CellNumber}",
                    ag => c.HasTypedAntigen(ag) ? c.GetAntigen(ag) == "+" : null,
                    ag => c.IsHomozygousFor(ag)));
            }
        }
        foreach (var vial in db.GetSelectedCells(activeOnly: true).Where(v => v.IsInStock))
        {
            var v = vial;
            bool? Pos(string ag) => v.Antigens.TryGetValue(ag, out var x)
                ? x is "+" or "++" ? true : x == "-" ? false : null
                : null;
            list.Add(new InventoryCell(
                $"selected cell {vial.CellLabel}" + (string.IsNullOrWhiteSpace(vial.LotNumber) ? "" : $" (lot {vial.LotNumber})"),
                Pos,
                ag => v.Antigens.TryGetValue(ag, out var x) && (x == "++"
                      || (x == "+" && AntigenConstants.AntitheticalPairs.TryGetValue(ag, out var partner)
                          && v.Antigens.TryGetValue(partner, out var y) && y == "-"))));
        }
        return list;
    }

    // ── Low-incidence ─────────────────────────────────────────────────────

    private static void LowIncidenceWorkup(AnalysisContext context, AnalysisResult result, List<InventoryCell> inventory)
    {
        int required = AnalysisRules.IdentificationCellCount(context.Settings);
        foreach (var (antibody, st) in result.SuspectedStatistics.ToList())
        {
            var ag = antibody[5..];
            if (!LowIncidenceAntigens.Contains(ag) || st.MeetsIdentificationRule) continue;
            var (reactivePositive, nonreactivePositive, reactiveTotal) = CountUntreated(context, ag);
            if (reactivePositive == 0 || nonreactivePositive > 0) continue;
            var others = OtherCandidates(result, antibody);
            var positives = inventory.Where(c => c.Positive(ag) == true)
                .OrderByDescending(c => others.Count(o => c.Positive(o) == false))
                .Take(MaxCellsNamed).Select(c => c.Name).ToList();
            int need = Math.Max(0, required - st.PositiveAgPositiveCount);
            var rec = new WorkupRecommendation
            {
                Kind = WorkupRecommendation.LowIncidence,
                Antibody = antibody,
                Antigens = new List<string> { ag },
                Cells = positives,
                Explanation =
                    $"{antibody} is probable: {ag} is a low-incidence antigen, and {(reactivePositive == reactiveTotal ? "every" : $"{reactivePositive} of the {reactiveTotal}")} " +
                    $"reactive cell(s) carry it with no nonreactive {ag}+ cell. The {required} + {required} rule needs {need} more reactive {ag}+ cell(s). Not a diagnosis.",
            };
            rec.Steps.Add(positives.Count > 0
                ? $"Test {need} more {ag}+ cell(s): {string.Join("; ", positives)}."
                : $"Obtain {need} more {ag}+ cell(s) (selected cells, another panel lot or a reference laboratory); none is in the inventory.");
            rec.Steps.Add($"Type the patient's red cells for {ag} (expected negative).");
            rec.Steps.Add($"Until then report {antibody} as probable; {ag}-negative blood is easy to find, so crossmatch-compatible units are usually suitable.");
            result.WorkupRecommendations.Add(rec);
            st.Tier = IdentificationTier.Probable;
            st.TierReason = $"Low-incidence antigen {ag} on the reactive cell(s), none nonreactive; needs {need} more {ag}+ cell(s).";
        }
    }

    private static (int ReactivePositive, int NonreactivePositive, int ReactiveTotal) CountUntreated(AnalysisContext context, string ag)
    {
        int rp = 0, np = 0, rt = 0;
        foreach (var (runId, rxns) in context.ByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx) || ctx.Run.CellTreatment != CellTreatment.None) continue;
            if (!ctx.TypesAntigen(ag)) continue;
            var cells = context.CellsByNumber(ctx.Run.PanelId);
            foreach (var rxn in rxns)
            {
                if (rxn.CellNumber == "AC" || !cells.TryGetValue(rxn.CellNumber, out var cell) || !cell.HasTypedAntigen(ag)) continue;
                bool present = ctx.IsAntigenPresent(cell, ag);
                if (ctx.IsPositive(rxn)) { rt++; if (present) rp++; }
                else if (ctx.IsNegative(rxn) && present) np++;
            }
        }
        return (rp, np, rt);
    }

    // ── High-prevalence ───────────────────────────────────────────────────

    private static void HighPrevalenceWorkup(AnalysisContext context, AnalysisResult result, List<InventoryCell> inventory)
    {
        if (!result.ReactionPatterns.Any(p => p.Kind == ReactionPatternClassifier.HighPrevalence)) return;
        // Every evaluated cell on the ordinary runs reacts.
        int evaluated = 0, nonreactive = 0;
        foreach (var (runId, rxns) in context.ByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx) || AnalysisRules.IsAdsorptionRun(ctx)) continue;
            foreach (var rxn in rxns)
            {
                if (rxn.CellNumber == "AC") continue;
                if (ctx.IsPositive(rxn)) evaluated++;
                else if (ctx.IsNegative(rxn)) { evaluated++; nonreactive++; }
            }
        }
        if (evaluated == 0 || nonreactive > 0) return;
        bool uniform = UniformReactivity(context);

        var typing = PatientTypingOf(context);
        var typed = new List<string>();
        var untyped = new List<string>();
        var excluded = new List<string>();
        string? named = null;
        string namedWhy = string.Empty;
        foreach (var ag in AntigenConstants.HighPrevalenceAntigens)
        {
            bool onPanel = context.Contexts.Values.Any(c => c.TypesAntigen(ag)
                && context.PanelCells(c.Run.PanelId).Any(cell => cell.CellNumber != "AC" && cell.HasTypedAntigen(ag)));
            if (typing.TryGetValue(ag, out var pv) && pv == "+") { excluded.Add(ag); continue; }
            if (onPanel) typed.Add(ag); else untyped.Add(ag);
            if (named == null && typing.TryGetValue(ag, out var nv) && nv == "-")
            {
                named = "anti-" + ag;
                namedWhy = $"the patient types {ag}-negative and every {ag}+ cell reacts";
            }
        }

        var rec = new WorkupRecommendation
        {
            Kind = WorkupRecommendation.HighPrevalence,
            Antibody = named,
            Antigens = typed.Concat(untyped).ToList(),
        };
        rec.Explanation =
            $"Every one of the {evaluated} evaluated cells reacts and the autocontrol is negative: this favours an alloantibody to a " +
            "high-prevalence antigen over a warm autoantibody. " +
            (named != null
                ? $"{named} is probable: {namedWhy}. "
                : "The panels carry no antigen-negative cell, so the specificity cannot be named from these cells. ") +
            (typed.Count > 0 ? $"High-incidence antigens on the panels, all positive: {string.Join(", ", typed)}. " : "") +
            (excluded.Count > 0 ? $"Unlikely, the patient carries them: {string.Join(", ", excluded)}. " : "") +
            "Not a diagnosis.";
        rec.Steps.Add($"Phenotype the patient's red cells for the high-incidence antigens ({string.Join(", ", rec.Antigens.Take(10))}); " +
                      "an antigen-negative patient points to the antibody.");
        var rare = inventory
            .Select(c => (c.Name, Negative: rec.Antigens.Where(a => c.Positive(a) == false).ToList()))
            .Where(x => x.Negative.Count > 0)
            .Take(MaxCellsNamed)
            .Select(x => $"{x.Name} ({string.Join(" ", x.Negative.Select(a => a + "-"))})")
            .ToList();
        rec.Cells = rare;
        rec.Steps.Add(rare.Count > 0
            ? $"Test rare antigen-negative cells from the inventory: {string.Join("; ", rare)}."
            : "Obtain rare antigen-negative cells (k-, Kp(b-), Js(b-), Lu(b-), Yt(a-), Vel-...) from a reference laboratory; none is in the inventory.");
        rec.Steps.Add("Test DTT-treated cells: Kell (k, Kpb, Jsb), Yt, Dombrock, LW and Knops antigens are DTT-sensitive, and so is daratumumab (anti-CD38) interference; " +
                      "ficin destroys Ch/Rg, In and JMH; Ch/Rg are neutralized by pooled plasma and Sda by urine; titrate for HTLA.");
        rec.Steps.Add("Ask whether the patient receives daratumumab or another anti-CD38 therapy.");
        rec.Steps.Add("Refer to a reference laboratory for identification; antigen-negative units may need a rare-donor program, and family members are a source of compatible blood.");
        result.WorkupRecommendations.Add(rec);

        // Name the high-incidence antigens on the panels as candidates: probable when the
        // patient's typing points to one, otherwise possible when every cell reacts alike (one
        // antibody to an antigen every cell carries; a mixture gives varied grades or phases).
        if (named == null && !uniform) return;
        int required = AnalysisRules.IdentificationCellCount(context.Settings);
        foreach (var ag in typed)
        {
            var antibody = "anti-" + ag;
            if (context.RuledOut.ContainsKey(antibody) || result.Suspected.ContainsKey(antibody)) continue;
            if (named != null && named != antibody) continue;
            int positive = context.Contexts.Values.Where(c => c.Run.CellTreatment == CellTreatment.None && c.TypesAntigen(ag))
                .Select(c => c.Run.PanelId).Distinct()
                .Sum(id => context.PanelCells(id).Count(cell => cell.CellNumber != "AC" && cell.HasTypedAntigen(ag) && cell.GetAntigen(ag) == "+"));
            var score = context.AllScores.TryGetValue(antibody, out var sc) ? sc : 0.5;
            result.Suspected[antibody] = score;
            result.SuspectedStatistics[antibody] = new SuspectedStatistics
            {
                CombinedScore = score,
                PatternScore = 1,
                FisherPValue = 1,
                PositiveAgPositiveCount = positive,
                NegativeAgNegativeCount = 0,
                IdentificationRequired = required,
                Tier = named == antibody ? IdentificationTier.Probable : IdentificationTier.Possible,
                TierReason = named == antibody
                    ? $"High-prevalence workup: {namedWhy}; needs {ag}-negative cells to complete the rule."
                    : $"High-prevalence workup: every {ag}+ cell reacts and no {ag}-negative cell was tested.",
                RankNote = "Named by the high-prevalence workup, not by a Fisher score: no antigen-negative cell was tested.",
            };
        }
    }

    /// <summary>True when every reactive cell reacts in the same phases, with strongest grades within one grade.</summary>
    private static bool UniformReactivity(AnalysisContext context)
    {
        var profiles = new List<(bool Cold, bool Iat, double Strength)>();
        foreach (var (runId, rxns) in context.ByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx) || AnalysisRules.IsAdsorptionRun(ctx)) continue;
            foreach (var rxn in rxns)
            {
                if (rxn.CellNumber == "AC" || !ctx.IsPositive(rxn)) continue;
                var o = ReactionPatternClassifier.Observe(rxn, ctx);
                var (_, strongest) = ctx.GetStrongestPhase(rxn);
                profiles.Add((o.ColdPhaseReactive, o.IatPhaseReactive, ReactionGrade.Strength(strongest)));
            }
        }
        return profiles.Count > 0
               && profiles.Select(p => (p.Cold, p.Iat)).Distinct().Count() == 1
               && profiles.Max(p => p.Strength) - profiles.Min(p => p.Strength) <= 1;
    }

    private static Dictionary<string, string> PatientTypingOf(AnalysisContext context)
    {
        if (context.Db?.GetSpecimen(context.SpecimenId) is not Specimen specimen || string.IsNullOrWhiteSpace(specimen.Phenotype))
            return new Dictionary<string, string>(StringComparer.Ordinal);
        var settings = context.Settings;
        var transfusion = TransfusionContext.Assess(
            specimen.TransfusionStatus, specimen.LastTransfusionDate, specimen.CreatedDate,
            settings.RecentTransfusionWindowDays, specimen.Phenotype, specimen.Notes, specimen.TransfusionProducts);
        var typing = PatientTypingParser.Parse(specimen.Phenotype, specimen.PreviousAntibodies, specimen.Notes,
            specimen.Genotype, transfusion);
        return typing.PhenotypeUnreliable ? new Dictionary<string, string>(StringComparer.Ordinal) : typing.Antigens;
    }

    // ── Tiers ─────────────────────────────────────────────────────────────

    private static void AssignTiers(AnalysisContext context, AnalysisResult result)
    {
        var solution = result.AntibodySolution;
        var members = solution is { Applied: true } ? solution.Antibodies : new List<string>();
        var top = result.Suspected.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).FirstOrDefault();
        foreach (var (antibody, st) in result.SuspectedStatistics)
        {
            if (st.MeetsIdentificationRule)
            {
                st.Tier = IdentificationTier.MeetsRule;
                st.TierReason = $"Meets the {st.IdentificationRuleLabel} rule. Evidence only: confirm the identification on Final ID.";
                continue;
            }
            if (st.Tier == IdentificationTier.Probable && st.TierReason.Length > 0) continue;
            // A reconsidered rule-out (round 3 #1) keeps its reason: still ruled out, evidence suggests a false negative.
            if (context.ReconsideredRuleouts.TryGetValue(antibody, out var reconsidered))
            {
                st.Tier = IdentificationTier.Possible;
                st.TierReason = reconsidered.Reason;
                continue;
            }
            bool explaining = members.Contains(antibody) || (members.Count == 0 && antibody == top);
            if (explaining && st.ConflictingCells.Count == 0 && st.PositiveAgPositiveCount > 0
                && result.Suspected.TryGetValue(antibody, out var score) && score >= 0.6)
            {
                st.Tier = IdentificationTier.Probable;
                st.TierReason = members.Contains(antibody)
                    ? $"Part of the set that explains the reactive cells ({solution!.Display}); short of the {st.IdentificationRuleLabel} rule, so selected cells are needed."
                    : $"The leading candidate; short of the {st.IdentificationRuleLabel} rule, so selected cells are needed.";
            }
            else
            {
                st.Tier = IdentificationTier.Possible;
                st.TierReason = st.ConflictingCells.Count > 0
                    ? $"Not excluded, but {st.ConflictingCells.Count} antigen-positive cell(s) did not react."
                    : solution?.Demoted.TryGetValue(antibody, out var why) == true ? $"Not excluded. {why}" : "Not excluded; the evidence does not single it out.";
            }
        }
    }

    // ── Gap plans ─────────────────────────────────────────────────────────

    private static List<string> OtherCandidates(AnalysisResult result, string antibody)
    {
        var s = result.AntibodySolution;
        var set = s is { Applied: true } && s.Antibodies.Contains(antibody)
            ? s.Antibodies
            : result.Suspected.OrderByDescending(kv => kv.Value).Take(3).Select(kv => kv.Key).ToList();
        return set.Where(a => a != antibody).Select(a => a[5..]).ToList();
    }

    private static List<IdentificationGapPlan> GapPlans(AnalysisContext context, AnalysisResult result, List<InventoryCell> inventory)
    {
        var plans = new List<IdentificationGapPlan>();
        foreach (var (antibody, st) in result.SuspectedStatistics
                     .Where(kv => !kv.Value.MeetsIdentificationRule && kv.Value.Tier != IdentificationTier.Possible)
                     .OrderByDescending(kv => result.Suspected.TryGetValue(kv.Key, out var s) ? s : 0)
                     .Take(MaxGapPlans))
        {
            var ag = antibody[5..];
            if (!AntigenConstants.IsKnown(ag)) continue;
            int needPos = Math.Max(0, st.IdentificationRequired - st.PositiveAgPositiveCount);
            int needNeg = Math.Max(0, st.IdentificationRequired - st.NegativeAgNegativeCount);
            var others = OtherCandidates(result, antibody);
            bool dosage = AntigenConstants.AntitheticalPairs.ContainsKey(ag);
            var plan = new IdentificationGapPlan
            {
                Antibody = antibody,
                Antigen = ag,
                Required = st.IdentificationRequired,
                PositiveHave = st.PositiveAgPositiveCount,
                NegativeHave = st.NegativeAgNegativeCount,
                NeedPositive = needPos,
                NeedNegative = needNeg,
            };
            if (needPos > 0)
                plan.PositiveCells = inventory
                    .Where(c => c.Positive(ag) == true)
                    .OrderByDescending(c => others.Count(o => c.Positive(o) == false))
                    .ThenByDescending(c => dosage && c.Homozygous(ag))
                    .Take(Math.Max(needPos, MaxCellsNamed)).Select(c => c.Name).ToList();
            if (needNeg > 0)
                plan.NegativeCells = inventory
                    .Where(c => c.Positive(ag) == false)
                    .OrderByDescending(c => others.Count(o => c.Positive(o) == false))
                    .Take(Math.Max(needNeg, MaxCellsNamed)).Select(c => c.Name).ToList();
            var parts = new List<string>
            {
                $"{antibody}: {st.PositiveAgPositiveCount} of {st.IdentificationRequired} reactive {ag}+ and " +
                $"{st.NegativeAgNegativeCount} of {st.IdentificationRequired} nonreactive {ag}- cells."
            };
            var avoid = others.Count > 0 ? $", negative for {string.Join(", ", others)} where possible" : string.Empty;
            if (needPos > 0)
                parts.Add(plan.PositiveCells.Count >= needPos
                    ? $"Test {needPos} more {(dosage ? "homozygous " : "")}{ag}+ cell(s){avoid}: {string.Join("; ", plan.PositiveCells)}."
                    : plan.PositiveCells.Count > 0
                        ? $"Needs {needPos} more {ag}+ cell(s); the inventory has {plan.PositiveCells.Count} ({string.Join("; ", plan.PositiveCells)}); obtain the rest from a reference laboratory."
                        : $"Needs {needPos} more {ag}+ cell(s); none is in the inventory (obtain selected cells).");
            if (needNeg > 0)
                parts.Add(plan.NegativeCells.Count >= needNeg
                    ? $"Test {needNeg} more {ag}- cell(s){avoid}: {string.Join("; ", plan.NegativeCells)}."
                    : plan.NegativeCells.Count > 0
                        ? $"Needs {needNeg} more {ag}- cell(s); the inventory has {plan.NegativeCells.Count} ({string.Join("; ", plan.NegativeCells)}); obtain the rest from a reference laboratory."
                        : $"Needs {needNeg} more {ag}- cell(s); none is in the inventory (obtain selected cells).");
            if (needPos == 0 && needNeg == 0 && st.ConflictingCells.Count > 0)
                parts.Add($"The counts are met, but {st.ConflictingCells.Count} {ag}+ cell(s) did not react: repeat them or test more homozygous {ag}+ cells.");
            plan.Explanation = string.Join(" ", parts);
            plans.Add(plan);
        }
        _ = context;
        return plans;
    }
}

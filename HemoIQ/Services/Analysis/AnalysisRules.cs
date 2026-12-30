using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Rules shared by several analysis stages: run gating for ordinary scores, panreactivity,
/// the dosage rule for rule-outs, and the one-sided Fisher exact test.
/// </summary>
public static class AnalysisRules
{
    public static string RunName(RunContext ctx) =>
        string.IsNullOrWhiteSpace(ctx.Run.DisplayLabel) ? ctx.Run.SerumTreatment.ToString() : ctx.Run.DisplayLabel;

    public static bool SerumRemovesAntibody(RunContext ctx, string antibody) =>
        ctx.AbsorbedAntibodies.Any(a => RuleoutPolicy.SameAntibody(a, antibody));

    public static bool IsAdsorptionRun(RunContext ctx) =>
        ctx.IsAutoAdsorbed || ctx.AbsorbedAntibodies.Count > 0
        || ctx.Run.SerumTreatment == SerumTreatment.AlloAdsorption;

    /// <summary>
    /// An adsorbed aliquot is not ordinary panel evidence for specificities
    /// that aliquot is expected to remove. Removal and survival stay on the
    /// absorption comparison.
    /// </summary>
    public static bool ExcludedFromOrdinaryScores(
        RunContext ctx, string antibody, ISet<int> panreactiveUntreatedRunIds, ISet<string> exclusions)
    {
        if (panreactiveUntreatedRunIds.Contains(ctx.Run.RunId))
            return true;
        if (ctx.PrewarmRemoves(antibody))
        {
            exclusions.Add(
                $"{RunName(ctx)} is prewarmed, which is expected to remove cold-reacting {antibody}; " +
                "its reactions were excluded from that antibody's probability and pattern scores. Not a diagnosis.");
            return true;
        }
        if (!SerumRemovesAntibody(ctx, antibody)) return false;
        var label = string.IsNullOrWhiteSpace(ctx.Run.DisplayLabel)
            ? ctx.Run.SerumTreatment.ToString()
            : ctx.Run.DisplayLabel;
        exclusions.Add(
            $"{label} is expected to remove {antibody}; reactions on this aliquot were " +
            "excluded from ordinary probability and pattern scores. Review the absorption " +
            "comparison for removal or survival. Not a diagnosis.");
        return true;
    }

    /// <summary>At least 4 evaluated cells, and at least 80 % of them reactive.</summary>
    public static bool IsPanreactive(
        RunContext ctx, List<Reaction> reactions, out int reactive, out int evaluated)
    {
        reactive = 0;
        evaluated = 0;
        foreach (var rxn in reactions)
        {
            if (string.Equals(rxn.CellNumber, "AC", StringComparison.OrdinalIgnoreCase)) continue;
            var positive = ctx.IsPositive(rxn);
            if (!positive && !ctx.IsNegative(rxn)) continue;
            evaluated++;
            if (positive) reactive++;
        }
        return evaluated >= 4 && reactive * 5 >= evaluated * 4;
    }

    /// <summary>
    /// A nonreactive antigen-positive cell counts toward the rule-out when the antigen has no
    /// antithetical partner, the cell is homozygous, or the rules allow heterozygous cells.
    /// </summary>
    public static bool CanRuleOut(string antigen, PanelCell cell, List<Rule> rules)
    {
        if (cell.GetAntigen(antigen) != "+") return false;
        if (!AntigenConstants.AntitheticalPairs.ContainsKey(antigen))
            return true;
        if (cell.IsHomozygousFor(antigen)) return true;
        return RuleoutPolicy.HeterozygousAllowed(antigen, rules);
    }

    /// <summary>The number of identification cells required (Ag+ reactive and Ag- nonreactive), 1 to 3.</summary>
    public static int IdentificationCellCount(LabSettings settings)
    {
        int required = settings.IdentificationCellCount;
        if (required < 1 || required > 3) required = 3;
        return required;
    }

    // ── Identification rule (round 3 #18) ─────────────────────────────────

    /// <summary>Largest one-sided Fisher p that meets the "Fisher p ≤ 0.05" identification rule (AABB; Kanter).</summary>
    public const double FisherRuleMaxP = 0.05;

    /// <summary>
    /// Reactive antigen-positive donor cells the Fisher rule needs at least. With one reactive cell
    /// and 19 nonreactive antigen-negative cells p is already 0.05, but a single reactive cell is not
    /// an identification; two reactive cells with 9 nonreactive (Kanter's anti-K example) give p ≈ 0.018.
    /// </summary>
    public const int FisherRuleMinPositiveCells = 2;

    /// <summary>The lab's identification rule mode, "3+3", "Fisher" or "Either" (unknown text reads as "3+3").</summary>
    public static string IdentificationRuleMode(LabSettings settings) =>
        Array.IndexOf(LabSettings.IdentificationRuleModes, settings.IdentificationRuleMode) >= 0
            ? settings.IdentificationRuleMode : LabSettings.DefaultIdentificationRuleMode;

    /// <summary>
    /// Whether the cell evidence meets the lab's identification rule (before conflicting cells are
    /// considered), and by which route: "cells" (N + N) or "fisher" (p ≤ 0.05 with at least
    /// <see cref="FisherRuleMinPositiveCells"/> reactive antigen-positive cells). Empty when not met.
    /// </summary>
    public static string IdentificationRuleMetBy(LabSettings settings, int positive, int negative, double? fisherP)
    {
        var n = IdentificationCellCount(settings);
        var mode = IdentificationRuleMode(settings);
        bool cells = positive >= n && negative >= n;
        bool fisher = fisherP is double p && p <= FisherRuleMaxP && positive >= FisherRuleMinPositiveCells && negative >= 1;
        return mode switch
        {
            LabSettings.RuleModeFisher => fisher ? "fisher" : "",
            LabSettings.RuleModeEither => cells ? "cells" : fisher ? "fisher" : "",
            _ => cells ? "cells" : "",
        };
    }

    /// <summary>
    /// The Fisher part of the combined score (round 3 #20), continuous in p: 1 − p below p = 0.5
    /// (unchanged from before round 3), then a straight line from 0.5 down to 0 at
    /// <see cref="FisherRampEnd"/>, and 0 above. Before round 3 it dropped from 0.5 to 0 at p = 0.5, so
    /// a table at p = 0.4999 scored 0.5 and one at p = 0.5 scored nothing.
    /// </summary>
    public static double FisherComponent(double p) =>
        p < 0.5 ? 1 - p
        : p < FisherRampEnd ? 0.5 * (FisherRampEnd - p) / (FisherRampEnd - 0.5)
        : 0.0;

    /// <summary>Where <see cref="FisherComponent"/> reaches 0.</summary>
    public const double FisherRampEnd = 0.6;

    // ── Fisher's Exact Test ───────────────────────────────────────────────

    public static double FisherExactOneSided(int a, int b, int c, int d)
    {
        int n = a + b + c + d;
        int r1 = a + b;
        int c1 = a + c;
        double pValue = 0;
        int kMax = Math.Min(r1, c1);
        for (int k = a; k <= kMax; k++)
            pValue += HypergeometricPmf(n, c1, r1, k);
        return Math.Min(1.0, Math.Max(0.0, pValue));
    }

    private static double HypergeometricPmf(int n, int K, int draws, int k)
    {
        if (k < Math.Max(0, draws + K - n) || k > Math.Min(draws, K)) return 0;
        return Math.Exp(
            LogBinom(K, k) + LogBinom(n - K, draws - k) - LogBinom(n, draws));
    }

    private static double LogBinom(int n, int k)
    {
        if (k < 0 || k > n) return double.NegativeInfinity;
        return LogFactorial(n) - LogFactorial(k) - LogFactorial(n - k);
    }

    private static double LogFactorial(int n)
    {
        double r = 0;
        for (int i = 2; i <= n; i++) r += Math.Log(i);
        return r;
    }
}

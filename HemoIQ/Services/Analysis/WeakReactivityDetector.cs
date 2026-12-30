using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Weak-batch detection (round 3 #9). When every reactive panel cell is weak (the strongest grade
/// in any interpretable phase is at most <see cref="MaxWeakGrade"/>, 1+), a weak antibody can leave a
/// heterozygous cell just negative, so a nonreactive heterozygous cell is poor evidence against it.
/// In a weak batch the rule-out stage does not count heterozygous cells (even where a rule allows
/// them) and the likelihood uses the lab's weak-batch heterozygous false-negative rate. The lab can
/// switch the detector off, or treat every analysis as weak (<see cref="LabSettings.WeakBatchMode"/>).
/// </summary>
public static class WeakReactivityDetector
{
    /// <summary>The strongest grade (0–4 scale, w+ = 0.5) that still counts as weak.</summary>
    public const double MaxWeakGrade = 1.0;
    /// <summary>Reactive panel cells needed before the detector judges the batch (fewer is not a pattern).</summary>
    public const int MinReactiveCells = 3;

    public static WeakReactivityAssessment Assess(AnalysisContext context)
    {
        var settings = context.Settings;
        var mode = Array.IndexOf(LabSettings.WeakBatchModes, settings.WeakBatchMode) >= 0 ? settings.WeakBatchMode : "Auto";
        int reactive = 0;
        double strongest = 0;
        foreach (var (runId, reactions) in context.ByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
            foreach (var rxn in reactions)
            {
                if (string.Equals(rxn.CellNumber, "AC", StringComparison.OrdinalIgnoreCase)) continue;
                if (!ctx.IsPositive(rxn)) continue;
                reactive++;
                strongest = Math.Max(strongest, RunContext.ReactionToNumeric(ctx.GetStrongestPhase(rxn).value));
            }
        }
        var weak = mode switch
        {
            "On" => true,
            "Off" => false,
            _ => reactive >= MinReactiveCells && strongest <= MaxWeakGrade,
        };
        var fn = Math.Clamp(weak ? settings.WeakBatchHeterozygousFalseNegativePercent : settings.LikelihoodHeterozygousFalseNegativePercent, 1, 80);
        return new WeakReactivityAssessment
        {
            IsWeak = weak,
            Mode = mode,
            ReactiveCells = reactive,
            StrongestGrade = strongest,
            HeterozygousFalseNegativePercent = fn,
            Explanation = !weak ? string.Empty
                : mode == "On"
                    ? $"Weak-batch handling is on in Preferences: heterozygous cells are not counted as rule-outs, and the likelihood assumes a heterozygous cell misses the antibody {fn}% of the time."
                    : $"Weak reactivity: all {reactive} reactive cell(s) are {Grade(strongest)} or weaker, so a weak antibody may leave heterozygous cells just negative. " +
                      $"Heterozygous cells are not counted as rule-outs, and the likelihood assumes a heterozygous cell misses the antibody {fn}% of the time. " +
                      "Consider an enhancement medium (PEG) or a more sensitive method. Evidence for review, not a diagnosis.",
        };
    }

    private static string Grade(double g) => g <= 0.5 ? "w+" : $"{g:0}+";
}

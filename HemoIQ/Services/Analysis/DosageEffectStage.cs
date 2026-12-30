using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 15. Reports a dosage effect for each suspected antibody (reconsidered rule-outs included) to an antigen
/// with an antithetical partner, from the dosage evidence read before scoring
/// (<see cref="DosageEvidenceStage"/>, round 3 #6, #7). A dosage effect is reported when the grade-trend
/// test finds homozygous cells reacting more strongly than heterozygous ones (one-sided Mann–Whitney
/// p ≤ <see cref="DosageEvidence.TrendAlpha"/> in some phase), or when the dosage signature holds. This
/// replaces the fixed thresholds used before round 3 (score ≥ 0.6, homozygous mean half a grade higher).
/// Untreated and enzyme-treated runs are read apart; the untreated reading is reported when both show it.
/// </summary>
public sealed class DosageEffectStage : IAnalysisStage
{
    /// <summary>A trend this significant, or the dosage signature, is reported as "high".</summary>
    public const double HighSeverityPValue = 0.01;

    public string Name => "DosageEffects";

    public string Execute(AnalysisContext context)
    {
        context.DosageEffects = DetectDosageEffects(context);
        return context.DosageEffects.Count == 0
            ? "no dosage effect"
            : "dosage effect for " + string.Join(", ", context.DosageEffects.Select(d => d.Antibody));
    }

    public static List<DosageEffect> DetectDosageEffects(AnalysisContext context)
    {
        var effects = new List<DosageEffect>();
        foreach (var antibody in context.Suspected.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var groups = context.DosageAssessments.Where(a => a.Antibody == antibody).ToList();
            if (groups.Count == 0) continue;
            var signature = context.HasDosageSignature(antibody);
            var shown = groups.Where(a => a.TrendPresent || (signature && a.Signature))
                .OrderBy(a => a.Group == DosageEvidence.Untreated ? 0 : 1).FirstOrDefault();
            if (shown == null) continue;
            double? rate = context.HeterozygousFalseNegativeRates.TryGetValue(antibody, out var r) ? r : null;
            effects.Add(new DosageEffect
            {
                Antibody = antibody,
                Antigen = shown.Antigen,
                AvgHomozygous = shown.AvgHomozygous,
                AvgHeterozygous = shown.AvgHeterozygous,
                HomozygousCount = shown.HomozygousReactive + shown.HomozygousNonreactive,
                HeterozygousCount = shown.HeterozygousReactive + shown.HeterozygousNonreactive,
                Severity = signature || shown.TrendPValue <= HighSeverityPValue ? "high" : "medium",
                Group = shown.Group,
                Phase = shown.Phase,
                TrendPValue = shown.TrendPValue < 1 ? shown.TrendPValue : null,
                Signature = signature,
                HeterozygousFalseNegativeRate = rate,
                Explanation = Explain(antibody, shown, signature, rate),
            });
        }
        return effects;
    }

    /// <summary>One sentence: the signature or the trend, and the rate the likelihood uses.</summary>
    public static string Explain(string antibody, DosageAssessment a, bool signature, double? rate)
    {
        var where = a.Group == DosageEvidence.Enzyme ? " on enzyme-treated cells" : "";
        var text = signature
            ? $"Pattern consistent with a dosage-dependent {antibody}{where}: the {a.HomozygousReactive} reactive {a.Antigen}+ cell(s) are homozygous and the " +
              $"{a.HeterozygousNonreactive} nonreactive {a.Antigen}+ cell(s) heterozygous, as expected. Heterozygous nonreactive cells do not count against it."
            : FormattableString.Invariant(
                $"{antibody}{where}: homozygous {a.Antigen}+ cells react more strongly than heterozygous ones (mean {a.AvgHomozygous:0.0#} against {a.AvgHeterozygous:0.0#}; ") +
              FormattableString.Invariant($"grade trend p = {a.TrendPValue:0.000} at {a.Phase}).");
        if (rate is double v)
            text += FormattableString.Invariant($" Heterozygous false-negative rate estimated from this panel: {v * 100:0}%.");
        return text + " Consider more homozygous cells.";
    }
}

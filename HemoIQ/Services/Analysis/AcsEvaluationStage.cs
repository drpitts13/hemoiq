using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 19. Decides whether the specimen can result as All Clinically Significant antibodies
/// ruled out: every configured antigen ruled out the required number of times, with antibodies
/// scoring at or above the ACS cutoff listed as exceptions.
/// </summary>
public sealed class AcsEvaluationStage : IAnalysisStage
{
    public string Name => "AcsEvaluation";

    public string Execute(AnalysisContext context)
    {
        // A rule-out the evidence questions (round 3 #1) does not count towards ACS until it is retested.
        var ruleouts = context.ReconsideredRuleouts.Count == 0 ? context.ObservedRuleouts
            : context.ObservedRuleouts.Where(kv => !context.ReconsideredRuleouts.ContainsKey(kv.Key))
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        context.Acs = Evaluate(ruleouts, context.AllScores, context.Settings);
        var acs = context.Acs;
        return acs.IsEligible ? "ACS eligible"
            : acs.IsEligibleWithException ? $"ACS eligible with {acs.Exceptions.Count} exception(s)"
            : $"ACS not met: {acs.Shortfalls.Count} shortfall(s)";
    }

    public static AcsEvaluation Evaluate(
        Dictionary<string, int> ruledOut,
        Dictionary<string, double> allCombinedScores,
        LabSettings settings)
    {
        var required = settings.AcsRuleoutCount;
        if (required < 1 || required > 5) required = 3;

        var acsAntigens = settings.AcsAntigenList();
        var acs = new AcsEvaluation { RequiredRuleoutCount = required, Antigens = acsAntigens.ToList() };
        foreach (var ag in acsAntigens)
        {
            var antibody = $"anti-{ag}";
            ruledOut.TryGetValue(antibody, out var count);
            if (count < required)
                acs.Shortfalls.Add(new AcsShortfall
                {
                    Antibody = antibody,
                    Count = count,
                    Required = required
                });
        }

        foreach (var (antibody, score) in allCombinedScores.OrderByDescending(x => x.Value))
        {
            if (score < AntigenConstants.AcsProbabilityCutoff) continue;
            ruledOut.TryGetValue(antibody, out var count);
            acs.Exceptions.Add(new AcsExceptionAntibody
            {
                Antibody = antibody,
                CombinedScore = score,
                RuleoutCount = count
            });
        }

        var allCsRuledOut = acs.Shortfalls.Count == 0;
        acs.IsEligible = allCsRuledOut && acs.Exceptions.Count == 0;
        acs.IsEligibleWithException = allCsRuledOut && acs.Exceptions.Count > 0;

        if (allCsRuledOut)
        {
            var parts = new List<string> { AntigenConstants.AcsResultText };
            foreach (var ex in acs.Exceptions)
                parts.Add(ex.Antibody);
            acs.SuggestedCombinedResult = string.Join("; ", parts);
            acs.SuggestedComment = string.Join("; ",
                acs.Exceptions.Select(ex =>
                    $"{ex.Antibody} ruled out {ex.RuleoutCount} time{(ex.RuleoutCount == 1 ? "" : "s")}"));
        }

        return acs;
    }
}

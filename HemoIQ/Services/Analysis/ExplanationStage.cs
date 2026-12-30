using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 26. Builds the per-candidate explanations (Explain Analysis) and the suggestion list:
/// critical warnings first, then important findings, then informational notes, without duplicates.
/// </summary>
public sealed class ExplanationStage : IAnalysisStage
{
    public string Name => "Explanations";

    public string Execute(AnalysisContext context)
    {
        var result = context.RequireResult();
        result.CandidateExplanations = AnalysisExplainer.Build(result);
        result.Suggestions = GenerateSuggestions(result);
        return $"{result.CandidateExplanations.Count} candidate explanation(s), {result.Suggestions.Count} suggestion(s)";
    }

    private static void AddUntypeableSuggestion(
        List<string> informational,
        AnalysisResult result,
        bool notTestedOnEveryCell,
        string reason)
    {
        var names = result.UntypeableSpecificities
            .Where(u => !u.IsClinicallySignificant && u.NotTestedOnEveryCell == notTestedOnEveryCell)
            .Select(u => u.Antibody)
            .ToList();
        if (names.Count == 0) return;
        var shown = string.Join(", ", names.Take(8));
        var more = names.Count > 8 ? $" (+{names.Count - 8} more)" : "";
        informational.Add($"Current panels also cannot type {shown}{more} {reason}");
    }

    public static List<string> GenerateSuggestions(AnalysisResult result)
    {
        var critical = new List<string>();
        var important = new List<string>();
        var informational = new List<string>();

        if (result.Acs.IsEligible)
        {
            informational.Add(
                $"All clinically significant antibodies are ruled out the required " +
                $"{result.Acs.RequiredRuleoutCount} times. Suggested result: {AntigenConstants.AcsResultText}.");
        }
        else if (result.Acs.IsEligibleWithException)
        {
            var names = string.Join(", ", result.Acs.Exceptions.Select(e => e.Antibody));
            important.Add(
                $"{names} ≥95% probability. You may result ACS and {names} " +
                $"({result.Acs.SuggestedComment}).");
        }
        else if (result.Acs.Shortfalls.Count > 0)
        {
            var list = string.Join(", ",
                result.Acs.Shortfalls.Select(s => $"{s.Antibody} ({s.Count}/{s.Required})"));
            informational.Add($"ACS not met: {list}.");
        }

        foreach (var ab in result.RuledOut.Keys)
            if (result.ReconsideredRuleoutFor(ab) is { } reconsidered)
                critical.Add($"WARNING: {ab} is ruled out, but evidence suggests a false-negative rule-out " +
                    $"(likelihood {reconsidered.LikelihoodRatioDisplay}:1 on the cells {reconsidered.ExplainedBy} does not explain). " +
                    $"It is not identified on this alone. {reconsidered.Retest}");
            else if (result.Suspected.ContainsKey(ab))
                critical.Add($"WARNING: {ab} is both ruled out and suspected. " +
                    "This may indicate weak antigen expression or testing issues.");

        foreach (var ev in result.RuleoutEvaluations.Where(e => !e.MeetsCriteria))
            informational.Add(ev.Explanation);

        if (result.UntypedClinicallySignificant.Count > 0)
        {
            var shown = string.Join(", ", result.UntypedClinicallySignificant.Take(8));
            var more = result.UntypedClinicallySignificant.Count > 8
                ? $" (+{result.UntypedClinicallySignificant.Count - 8} more)" : "";
            var ntOnPanel = new HashSet<string>(
                result.UntypeableSpecificities
                    .Where(u => u.NotTestedOnEveryCell)
                    .Select(u => u.Antigen),
                StringComparer.Ordinal);
            var reason = result.UntypedClinicallySignificant.All(ntOnPanel.Contains)
                ? "because that antigen is NT on every cell."
                : "because the antigen was not tested.";
            informational.Add(
                $"This panel does not type {shown}{more}. Those antibodies cannot be " +
                $"ruled out or supported from these cells {reason}");
        }

        AddUntypeableSuggestion(informational, result, notTestedOnEveryCell: true,
            "because that antigen is NT on every cell. This is not a rule-out.");
        AddUntypeableSuggestion(informational, result, notTestedOnEveryCell: false,
            "because those antigens were never imported. This is not a rule-out.");

        foreach (var (ab, ev) in result.SuspectedEvidence)
            if (ev.TotalConflicting > 0)
            {
                var ag = ab.Replace("anti-", "");
                important.Add($"{ab} has {ev.TotalConflicting} positive reaction(s) on " +
                    $"{ag}-negative cells. This suggests either multiple antibodies or dosage effect.");
            }

        foreach (var (ab, ev) in result.SuspectedEvidence)
            if (ev.Probability > 0.7 && ev.PatternQuality < 0.8)
                important.Add($"{ab} has high support score ({ev.Probability * 100:F1}%) but " +
                    "imperfect pattern fit. Consider additional testing to confirm.");

        foreach (var (ab, stats) in result.SuspectedStatistics)
        {
            var ag = ab.Replace("anti-", "");
            var n = stats.IdentificationRequired;
            if (stats.MeetsIdentificationRule)
            {
                informational.Add($"{ab} meets the {stats.IdentificationRuleLabel} identification rule " +
                    $"({stats.PositiveAgPositiveCount} Ag+ reactive, {stats.NegativeAgNegativeCount} Ag- nonreactive).");
            }
            else
            {
                if (stats.ConflictingCells.Count > 0)
                    important.Add($"{ab} does not meet the {stats.IdentificationRuleLabel} identification rule: " +
                        $"{stats.ConflictingCells.Count} {ag}+ cell(s) that should react did not " +
                        $"({string.Join("; ", stats.ConflictingCells)}). Review the specificity, or retest those cells.");
                if (stats.PositiveAgPositiveCount < n)
                {
                    var need = n - stats.PositiveAgPositiveCount;
                    important.Add($"{ab} has {stats.PositiveAgPositiveCount} of {n} required {ag}+ reactive cells. " +
                        $"Add {need} more {ag}+ cell(s) that react.");
                }
                if (stats.NegativeAgNegativeCount < n)
                {
                    var need = n - stats.NegativeAgNegativeCount;
                    important.Add($"{ab} has {stats.NegativeAgNegativeCount} of {n} required {ag}- nonreactive cells. " +
                        $"Add {need} more {ag}- cell(s) that do not react.");
                }
            }
        }

        foreach (var sep in result.SeparationEvaluations)
        {
            if (sep.MeetsCriterion) informational.Add(sep.Explanation);
            else important.Add(sep.Explanation);
        }
        var separationCells = result.SelectedCellRecommendations
            .Where(c => c.FillsSeparation && !c.IsExpired)
            .Select(c => $"{c.PanelName} cell {c.CellNumber}")
            .ToList();
        if (separationCells.Count > 0)
            important.Add($"Unused inventory cell(s) {string.Join(", ", separationCells)} have the phenotype needed " +
                          "to meet the multiple-antibody separation criterion if the serum reacts with them.");

        if (result.Suspected.Count > 1)
        {
            var top2 = result.Suspected.OrderByDescending(x => x.Value).Take(2).Select(x => x.Key);
            important.Add($"Pattern suggests multiple antibodies ({string.Join(", ", top2)}). " +
                "Consider adsorption/elution studies.");
        }

        if (result.CandidateExplanations.Count > 0)
            informational.Add(
                $"Explain Analysis lists {result.CandidateExplanations.Count} candidate(s) with rule-out, " +
                "supporting, conflicting, phenotype, and additional-testing evidence.");

        foreach (var note in result.SpecialReactionNotes)
            important.Add(note);

        foreach (var note in result.TransfusionRequirementNotes)
            critical.Add($"REVIEW: {note}");

        foreach (var pattern in result.ReactionPatterns)
            important.Add(pattern.Explanation);

        if (result.PatientPhenotypeUnreliable)
            important.Add("Patient phenotype cannot be interpreted for alloantibody exclusion. " +
                (string.IsNullOrEmpty(result.TransfusionContextNote)
                    ? "Recent transfusion or another configured limitation was noted."
                    : result.TransfusionContextNote));

        foreach (var c in result.PatientTypingConsiderations.Where(x => x.Kind == PatientTypingKind.Against))
        {
            if (result.Suspected.ContainsKey(c.Antibody))
                critical.Add($"WARNING: {c.Antibody} is suspected, but patient typing argues against it. {c.Explanation}");
        }

        foreach (var c in result.PatientTypingConsiderations.Where(x =>
                     x.Kind == PatientTypingKind.Predicted && x.PatientValue == "+"))
        {
            if (result.Suspected.ContainsKey(c.Antibody))
                critical.Add($"WARNING: {c.Antibody} is suspected, but the recorded genotype predicts a positive type. {c.Explanation}");
        }

        foreach (var c in result.PatientTypingConsiderations.Where(x => x.Kind == PatientTypingKind.Historical))
        {
            if (!result.Suspected.ContainsKey(c.Antibody))
                informational.Add($"{c.Explanation} Look for this specificity if the current pattern is incomplete.");
        }

        if (result.SelectedCellRecommendations.Count > 0)
        {
            var names = result.SelectedCellRecommendations
                .Take(3)
                .Select(c => $"{c.PanelName} cell {c.CellNumber}");
            important.Add(
                $"Selected cells {string.Join(", ", names)} may help resolve remaining candidates. " +
                result.SelectedCellRecommendations[0].Explanation);
        }

        foreach (var de in result.DosageEffects)
            important.Add(de.Explanation.Length > 0 ? de.Explanation
                : $"{de.Antibody} shows dosage effect (homozygous avg: {de.AvgHomozygous:F2}, " +
                $"heterozygous avg: {de.AvgHeterozygous:F2}). " +
                $"Consider additional homozygous {de.Antigen}+ cells.");

        // Special-panel suggestions
        foreach (var gate in result.GatedRuleouts)
            informational.Add($"NOTE: {gate.Antibody} cannot be ruled out from " +
                $"{gate.CellTreatmentLabel} reactions — {gate.Reason}");

        foreach (var inf in result.TreatmentInferences)
            important.Add(inf.Observation);

        foreach (var abs in result.AbsorptionConclusions)
        {
            if (!string.IsNullOrWhiteSpace(abs.Explanation))
                important.Add(abs.Explanation);
        }

        foreach (var exclusion in result.AdsorptionScoreExclusions)
            important.Add(exclusion);

        if (result.PatternMatches.Count > 0)
        {
            var best = result.PatternMatches[0];
            if (best.Confidence >= 1.0 && best.Matches >= 3)
                informational.Add($"Perfect pattern match for {best.Antibody} " +
                    $"({best.Matches} matches, 0 mismatches). This is strong evidence, not a confirmed identification.");
        }

        if (result.AntibodySolution is { Antibodies.Count: > 0 } solution)
            (solution.Applied ? important : informational).Add(solution.Explanation);
        foreach (var workup in result.WorkupRecommendations)
            important.Add($"{workup.Explanation} Workup: {workup.StepsDisplay}");
        foreach (var plan in result.IdentificationGapPlans)
            informational.Add($"Cells still needed for the identification rule: {plan.Explanation}");

        var common = new[] { "anti-D", "anti-E", "anti-K", "anti-c", "anti-C" };
        foreach (var ab in common)
        {
            if (result.RuledOut.ContainsKey(ab) || result.Suspected.ContainsKey(ab)) continue;
            informational.Add($"{ab} is not ruled out or suspected. " +
                "Consider adding appropriate cells if ruling out this antibody is required.");
            break;
        }

        return critical.Concat(important).Concat(informational).Distinct().ToList();
    }
}

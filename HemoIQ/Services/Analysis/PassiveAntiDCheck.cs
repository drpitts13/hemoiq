using System.Globalization;
using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Passive anti-D from RhIG (round 3 #26). When anti-D is suspected and the latest RhIG dose (the
/// specimen's RhIG date or a dose recorded for the patient) is within the lab's window, the anti-D
/// reactions are read for two things:
/// <list type="bullet">
/// <item><b>Weak:</b> every reactive D+ cell that no other suspected antibody explains reacts at
/// <see cref="MaxPassiveStrength"/> (1+) or less;</item>
/// <item><b>D-only:</b> no D− cell reacts, apart from cells another suspected (or solver-set) antibody
/// explains (anti-K on a K+ D− cell).</item>
/// </list>
/// Both hold: "Probably passive anti-D", with titre and timing advice. Otherwise "Possibly passive
/// anti-D". Either way anti-D stays suspected and every other antibody is worked up as usual.
/// </summary>
public static class PassiveAntiDCheck
{
    /// <summary>Strongest reaction read as weak passive anti-D (1+): a standard RhIG dose rarely gives more.</summary>
    public const double MaxPassiveStrength = 1;

    public static PassiveAntiDFinding? Assess(
        AnalysisContext context, Specimen specimen, IReadOnlyList<RhigDose> doses, int windowDays)
    {
        if (!context.Suspected.ContainsKey("anti-D") && context.Result?.Suspected.ContainsKey("anti-D") != true) return null;
        var reference = SpecimenDating.TryParse(specimen.CollectedAt, out var c) ? c.Date
            : SpecimenDating.TryParse(specimen.CreatedDate, out var cr) ? cr.Date : DateTime.Today;
        var dates = doses
            .Select(d => SpecimenDating.TryParse(d.DoseDate, out var dd) ? dd.Date : (DateTime?)null)
            .Where(d => d is DateTime dt && dt <= reference)
            .Select(d => d!.Value)
            .ToList();
        if (SpecimenDating.TryParse(specimen.RhigDate, out var own) && own.Date <= reference) dates.Add(own.Date);
        if (dates.Count == 0) return null;
        var latest = dates.Max();
        var days = (reference - latest).Days;
        if (days > windowDays) return null;

        // Other antibodies that can explain a reactive cell: the suspected list and the solver's antibody set.
        var suspected = (context.Result?.Suspected ?? context.Suspected).Keys
            .Concat(context.AntibodySolution?.Antibodies ?? new List<string>())
            .Where(a => !RuleoutPolicy.SameAntibody(a, "anti-D"))
            .Select(a => a.StartsWith("anti-", StringComparison.Ordinal) ? a[5..] : a)
            .Where(AntigenConstants.IsKnown)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        double strongest = 0;
        var dPositiveReactive = 0;
        var dNegativeReactive = new List<string>();
        foreach (var (runId, reactions) in context.ScoringByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx) || !ctx.TypesAntigen("D")) continue;
            if (AnalysisRules.IsAdsorptionRun(ctx)) continue;
            var cells = context.CellsByNumber(ctx.Run.PanelId);
            foreach (var rxn in reactions)
            {
                if (string.Equals(rxn.CellNumber, "AC", StringComparison.OrdinalIgnoreCase)) continue;
                if (!cells.TryGetValue(rxn.CellNumber, out var cell) || !cell.HasTypedAntigen("D")) continue;
                if (!ctx.IsPositive(rxn)) continue;
                // A cell another antibody explains says nothing about anti-D, whether it is D+ or D− (anti-K on a K+ D− cell).
                if (suspected.Any(ag => cell.HasTypedAntigen(ag) && ctx.IsAntigenPresent(cell, ag))) continue;
                if (!ctx.IsAntigenPresent(cell, "D"))
                {
                    dNegativeReactive.Add(rxn.CellNumber);
                    continue;
                }
                dPositiveReactive++;
                strongest = Math.Max(strongest, ReactionGrade.Strength(ctx.GetStrongestPhase(rxn).value));
            }
        }
        var weak = dPositiveReactive > 0 && strongest <= MaxPassiveStrength;
        var dOnly = dNegativeReactive.Count == 0;
        var probably = weak && dOnly;
        var grade = strongest <= 0 ? "none" : strongest < 1 ? ReactionGrade.Weak : ((int)Math.Round(strongest)).ToString(CultureInfo.InvariantCulture) + "+";
        var rhig = latest.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var label = probably ? "Probably passive anti-D" : "Possibly passive anti-D";
        var why = $"RhIG was given {rhig}, {days} day(s) before collection (window {windowDays} days); " +
                  (dPositiveReactive == 0
                      ? "no D+ cell reacts apart from cells another suspected antibody explains"
                      : $"the D+ cells not explained by another antibody react {(weak ? "weakly" : "more strongly than passive anti-D usually does")} (strongest {grade})") +
                  (dOnly ? (suspected.Count > 0 ? ", and no D− cell reacts apart from cells another suspected antibody explains" : ", and no D− cell reacts") : $", and D− cell(s) {string.Join(", ", dNegativeReactive.Distinct(StringComparer.Ordinal))} react") + ".";
        var advice = probably
            ? " Passive anti-D from RhIG usually titers 4 or less and declines over weeks: check the anti-D titer and the RhIG dose and timing before reporting an immune anti-D, and retest a later specimen if needed."
            : " Review the titer (passive anti-D usually 4 or less) and the RhIG timing before reporting an immune anti-D.";
        var others = suspected.Count > 0 || !dOnly
            ? " Other reactivity is worked up as usual: it is not explained by RhIG."
            : string.Empty;
        return new PassiveAntiDFinding
        {
            Label = label,
            ProbablyPassive = probably,
            Weak = weak,
            DOnly = dOnly,
            StrongestGrade = grade,
            DaysSinceRhig = days,
            RhigDate = rhig,
            Explanation = $"{label}: {why}{advice}{others} Not a diagnosis.",
        };
    }
}

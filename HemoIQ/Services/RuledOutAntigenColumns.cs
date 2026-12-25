using System;
using System.Collections.Generic;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>One run's recorded reactions, with the run's interpretation rules and panel cells.</summary>
    public sealed record RunRuleoutInput(
        RunContext Context,
        IReadOnlyDictionary<string, PanelCell> Cells,
        IReadOnlyList<Reaction> Reactions);

    /// <summary>
    /// Which antigen columns on the Reactions grid are ruled out for the specimen (red headers and
    /// "Hide ruled-out"). Counts nonreactive antigen-positive cells across all runs, gated by each
    /// run's treatment and the dosage rules, against the rule's or lab's required count.
    /// </summary>
    public static class RuledOutAntigenColumns
    {
        public static HashSet<string> Compute(IEnumerable<RunRuleoutInput> runs, IReadOnlyList<Rule> rules, int labDefault)
        {
            var observed = new Dictionary<string, int>(StringComparer.Ordinal); // per antigen, case kept
            foreach (var run in runs)
            {
                var ctx = run.Context;
                var antigens = AntigenConstants.GetAnalyzedAntigens(ctx.ExtraAntigens);
                foreach (var rxn in run.Reactions)
                {
                    if (rxn.CellNumber == "AC" || !ctx.IsNegative(rxn)) continue;
                    if (!run.Cells.TryGetValue(rxn.CellNumber, out var cell)) continue;

                    foreach (var ag in antigens)
                    {
                        if (!ctx.TypesAntigen(ag)) continue;
                        if (cell.GetAntigen(ag) != "+") continue;
                        if (!ctx.CanContributeRuleout(ag, cell)) continue;
                        if (!CanRuleOutAntigen(ag, cell, rules)) continue;
                        observed.TryGetValue(ag, out var count);
                        observed[ag] = count + 1;
                    }
                }
            }

            var result = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (ag, count) in observed)
            {
                var required = RuleoutPolicy.ResolveRequiredCount($"anti-{ag}", rules, labDefault);
                if (count >= required)
                    result.Add(ag);
            }
            return result;
        }

        /// <summary>
        /// A cell counts for an antigen with an antithetical partner only when it is homozygous,
        /// or a rule allows heterozygous cells for that antigen.
        /// </summary>
        public static bool CanRuleOutAntigen(string antigen, PanelCell cell, IReadOnlyList<Rule> rules)
        {
            if (!AntigenConstants.AntitheticalPairs.ContainsKey(antigen))
                return true;
            if (cell.IsHomozygousFor(antigen)) return true;
            return RuleoutPolicy.HeterozygousAllowed(antigen, rules);
        }
    }
}

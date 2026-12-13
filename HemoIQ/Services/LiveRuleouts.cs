using System;
using System.Collections.Generic;
using System.Linq;
using HemoIQ.Models;

namespace HemoIQ.Services
{
    /// <summary>One panel run's evidence for the live rule-out preview: its context, cells and current grades.</summary>
    public sealed class LiveRuleoutRun
    {
        public LiveRuleoutRun(RunContext context, string panelName, IReadOnlyList<PanelCell> cells,
            IReadOnlyList<Reaction> reactions, bool unsaved = false)
        {
            Context = context;
            PanelName = panelName;
            Cells = cells.ToDictionary(c => c.CellNumber, StringComparer.Ordinal);
            Reactions = reactions;
            Unsaved = unsaved;
        }

        public RunContext Context { get; }
        public string PanelName { get; }
        public IReadOnlyDictionary<string, PanelCell> Cells { get; }
        public IReadOnlyList<Reaction> Reactions { get; }

        /// <summary>The grades come from the screen and are not saved yet.</summary>
        public bool Unsaved { get; }

        public LiveRuleoutRun WithReactions(IReadOnlyList<Reaction> reactions, bool unsaved) =>
            new(Context, PanelName, Cells.Values.ToList(), reactions, unsaved);
    }

    /// <summary>A nonreactive antigen-positive cell that counts toward ruling an antibody out.</summary>
    public sealed record LiveRuleoutCell(string PanelName, string RunLabel, string CellNumber, bool Unsaved);

    public sealed class LiveRuleoutSummary
    {
        /// <summary>Antigens whose antibody has reached its required count of rule-out cells.</summary>
        public HashSet<string> RuledOut { get; } = new(StringComparer.Ordinal);

        /// <summary>Every counting cell per antigen, ruled out or not yet.</summary>
        public Dictionary<string, List<LiveRuleoutCell>> Cells { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, int> Required { get; } = new(StringComparer.Ordinal);

        /// <summary>Nonreactive cells not counted because they carry a called dosing antibody's antigen.</summary>
        public Dictionary<string, List<(LiveRuleoutCell Cell, string CalledAntigen)>> Withheld { get; } =
            new(StringComparer.Ordinal);

        /// <summary>Header tooltip: which cells ruled the antibody out, on which panel, and that this is a preview.</summary>
        public string Describe(string antigen)
        {
            var withheld = Withheld.TryGetValue(antigen, out var w) && w.Count > 0
                ? "\nNot counted (a called dosing antibody's antigen is on the cell): " + string.Join("; ",
                    w.Select(x => $"{x.Cell.PanelName}, {x.Cell.RunLabel}, cell {x.Cell.CellNumber} ({x.CalledAntigen}+, anti-{x.CalledAntigen} called)"))
                : "";
            if (!Cells.TryGetValue(antigen, out var cells) || cells.Count == 0)
                return withheld.Length == 0 ? string.Empty : $"anti-{antigen}: no counting cells so far." + withheld;
            var required = Required.TryGetValue(antigen, out var r) ? r : 1;
            var head = RuledOut.Contains(antigen)
                ? $"anti-{antigen} ruled out for this specimen: {cells.Count} nonreactive {antigen}+ cell(s), {required} required."
                : $"anti-{antigen}: {cells.Count} of {required} required nonreactive {antigen}+ cell(s) so far.";
            var lines = cells.Select(c =>
                $"  {c.PanelName}, {c.RunLabel}, cell {c.CellNumber}{(c.Unsaved ? " (unsaved)" : "")}");
            var tail = cells.Any(c => c.Unsaved)
                ? "Includes grades not saved yet. Save, then confirm on the Analysis tab."
                : "Confirm on the Analysis tab.";
            return head + "\n" + string.Join("\n", lines) + withheld + "\n" + tail;
        }
    }

    /// <summary>
    /// Live rule-out preview for one specimen, across every panel run attached to it, so a rule-out on any panel
    /// shows on the column headers of all of them while grades are being entered. It follows the analyzer's
    /// counting rules (interpretable negative, valid check cell, antigen typed and positive, not destroyed by the
    /// cell treatment, not removed from an adsorbed serum, dosage per the Rules tab, required count per rule or lab
    /// default). It is a preview: Run Analysis remains the reviewed result.
    /// </summary>
    public static class LiveRuleouts
    {
        public static LiveRuleoutSummary Compute(IEnumerable<LiveRuleoutRun> runs, IReadOnlyList<Rule> rules,
            int labDefaultRequired, IReadOnlyCollection<string>? calledDosingAntigens = null)
        {
            calledDosingAntigens ??= Array.Empty<string>();
            var summary = new LiveRuleoutSummary();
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
                        if (!ctx.TypesAntigen(ag) || cell.GetAntigen(ag) != "+") continue;
                        if (AntibodyAnalyzer.SerumRemovesAntibody(ctx, $"anti-{ag}")) continue;
                        if (!ctx.CanContributeRuleout(ag, cell)) continue;
                        if (CalledDosingRule.WithheldBy(ctx, cell, ag, calledDosingAntigens) is string calledBy)
                        {
                            if (!summary.Withheld.TryGetValue(ag, out var held))
                                summary.Withheld[ag] = held = new List<(LiveRuleoutCell, string)>();
                            held.Add((new LiveRuleoutCell(run.PanelName, ctx.Run.DisplayLabel, rxn.CellNumber, run.Unsaved), calledBy));
                            continue;
                        }
                        if (!DosageAllows(ag, cell, rules)) continue;
                        if (!summary.Cells.TryGetValue(ag, out var list))
                            summary.Cells[ag] = list = new List<LiveRuleoutCell>();
                        list.Add(new LiveRuleoutCell(run.PanelName, ctx.Run.DisplayLabel, rxn.CellNumber, run.Unsaved));
                    }
                }
            }

            foreach (var (ag, cells) in summary.Cells)
            {
                var required = RuleoutPolicy.ResolveRequiredCount($"anti-{ag}", rules, labDefaultRequired);
                summary.Required[ag] = required;
                if (cells.Count >= required)
                    summary.RuledOut.Add(ag);
            }
            return summary;
        }

        private static bool DosageAllows(string antigen, PanelCell cell, IReadOnlyList<Rule> rules)
        {
            if (!AntigenConstants.AntitheticalPairs.ContainsKey(antigen)) return true;
            if (cell.IsHomozygousFor(antigen)) return true;
            return RuleoutPolicy.HeterozygousAllowed(antigen, rules);
        }

        /// <summary>The grades on screen as reactions, so unsaved entries count the moment they are typed.</summary>
        public static Reaction ToReaction(int runId, string cellNumber, string isPhase, string c37, string ahg,
            string cc, IReadOnlyDictionary<string, string> extraPhases) => new()
        {
            RunId = runId,
            CellNumber = cellNumber,
            IS = isPhase,
            C37 = c37,
            AHG = ahg,
            CC = cc,
            ExtraPhases = new Dictionary<string, string>(extraPhases, StringComparer.OrdinalIgnoreCase),
        };
    }
}

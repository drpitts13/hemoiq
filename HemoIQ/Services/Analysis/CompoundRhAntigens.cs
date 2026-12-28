using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Compound Rh antigens: products of two Rh antigens made in cis (f = ce, Ce = rhi, cE, CE) or a
/// shared epitope (G on D+ or C+ cells). Every cell carrying the compound carries its components,
/// so an antibody to a component reproduces the compound's pattern; anti-f looks as good as
/// anti-c on most panels. The compound is an explanation only when no single component explains
/// the pattern, and it is never ranked above a component that does.
/// </summary>
public static class CompoundRhAntigens
{
    /// <summary>Compound antigen → the antigens it is built from.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Components =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["f"] = new[] { "c", "e" },
            ["Ce"] = new[] { "C", "e" },
            ["rhi"] = new[] { "C", "e" },
            ["cE"] = new[] { "c", "E" },
            ["CE"] = new[] { "C", "E" },
            ["G"] = new[] { "D", "C" },
        };

    public static bool IsCompound(string antigen) => Components.ContainsKey(antigen);

    /// <summary>
    /// True when the component explains the compound's reactivity: every reactive cell carrying
    /// the compound carries the component, and no cell that should react with an antibody to the
    /// component (homozygous, or an antigen without dosage) is nonreactive. A true anti-f, with
    /// nonreactive c+ f- cells, is therefore not explained by anti-c.
    /// </summary>
    public static bool ComponentExplains(AnalysisContext context, string compound, string component)
    {
        bool anyReactive = false;
        foreach (var (runId, reactions) in context.ByRun)
        {
            if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
            if (!ctx.TypesAntigen(compound) || !ctx.TypesAntigen(component)) continue;
            var cells = context.CellsByNumber(ctx.Run.PanelId);
            foreach (var rxn in reactions)
            {
                if (rxn.CellNumber == "AC" || !cells.TryGetValue(rxn.CellNumber, out var cell)) continue;
                if (!cell.HasTypedAntigen(compound) || !cell.HasTypedAntigen(component)) continue;
                bool hasCompound = ctx.IsAntigenPresent(cell, compound);
                bool hasComponent = ctx.IsAntigenPresent(cell, component);
                if (ctx.IsPositive(rxn) && hasCompound)
                {
                    anyReactive = true;
                    if (!hasComponent) return false;
                }
                if (ctx.IsNegative(rxn) && hasComponent && ShouldReact(cell, component)) return false;
            }
        }
        return anyReactive;
    }

    private static bool ShouldReact(PanelCell cell, string antigen) =>
        !AntigenConstants.AntitheticalPairs.ContainsKey(antigen) || cell.IsHomozygousFor(antigen);

    /// <summary>
    /// Ranks each suspected compound antigen just below the best-scoring suspected component that
    /// explains it, unless the solver chose the compound and not that component. Returns how many
    /// compounds were moved.
    /// </summary>
    public static int Apply(AnalysisContext context, AntibodySetSolution? solution)
    {
        int moved = 0;
        foreach (var (compound, parts) in Components)
        {
            var antibody = "anti-" + compound;
            if (!context.Suspected.TryGetValue(antibody, out var score)) continue;
            var explaining = parts
                .Select(p => "anti-" + p)
                .Where(p => context.Suspected.ContainsKey(p))
                .Where(p => !(solution?.Applied == true && solution.Antibodies.Contains(antibody)
                              && !solution.Antibodies.Contains(p)))
                .Where(p => ComponentExplains(context, compound, p[5..]))
                .OrderByDescending(p => context.Suspected[p])
                .ToList();
            if (explaining.Count == 0) continue;
            var best = explaining[0];
            var cap = Math.Round(context.Suspected[best] - 0.01, 3);
            if (score <= cap) continue;
            context.Suspected[antibody] = cap;
            if (context.SuspectedStatistics.TryGetValue(antibody, out var st))
            {
                st.UnadjustedScore ??= st.CombinedScore;
                st.CombinedScore = cap;
                st.RankNote = AppendNote(st.RankNote,
                    $"{compound} is a compound antigen ({string.Join(" + ", parts)}): every reactive {compound}+ cell also carries " +
                    $"{best[5..]}, and {best} explains the pattern, so {antibody} is ranked below {best}. " +
                    $"{antibody} is not excluded: a reactive {best[5..]}+ {compound}- cell supports {best}, and a nonreactive one would point to {antibody} instead.");
            }
            moved++;
        }
        return moved;
    }

    internal static string AppendNote(string existing, string note) =>
        string.IsNullOrEmpty(existing) ? note : existing + " " + note;
}

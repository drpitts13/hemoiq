using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Pairs a treated run (ficin, papain or DTT) with an untreated run of the same specimen on a
/// different panel when no untreated run of its own panel exists, for example an untreated panel of
/// one lot or vendor and a treated panel of another. Cells are matched by antigen profile, not by cell
/// number: each treated cell is paired with the unused untreated cell whose typed antigens agree best,
/// if at least <see cref="MinimumComparedAntigens"/> antigens are typed on both and at most
/// <see cref="MaximumDisagreeingAntigens"/> disagree. The pairs then feed the existing enzyme and DTT
/// comparisons and treatment inferences, and a per-antigen effect (abolished, enhanced, unchanged) is
/// counted over pairs whose cells both carry the antigen. Evidence for review, not a diagnosis.
/// </summary>
public static class CrossPanelTreatmentPairing
{
    public const int MinimumComparedAntigens = 8;
    public const int MaximumDisagreeingAntigens = 1;
    /// <summary>Pairs whose two cells both carry an antigen, needed before its effect is named.</summary>
    public const int MinimumPairsForEffect = 2;

    /// <summary>Comparisons keyed by treated run id, for every treated run without a same-panel untreated run.</summary>
    public static Dictionary<int, CrossPanelTreatmentComparison> Build(AnalysisContext context)
    {
        var comparisons = new Dictionary<int, CrossPanelTreatmentComparison>();
        var untreated = context.Contexts.Values
            .Where(c => c.Run.IsUntreated && context.ByRun.ContainsKey(c.Run.RunId))
            .ToList();
        var treated = context.Contexts.Values
            .Where(c => c.Run.CellTreatment is CellTreatment.Ficin or CellTreatment.Papain or CellTreatment.DTT
                        && context.ByRun.ContainsKey(c.Run.RunId))
            .ToList();
        var suspectedAntigens = context.Suspected.Keys
            .Select(ab => ab.StartsWith("anti-", StringComparison.Ordinal) ? ab[5..] : ab)
            .ToList();
        foreach (var t in treated)
        {
            if (context.Contexts.Values.Any(u => u.Run.IsUntreated && u.Run.PanelId == t.Run.PanelId)) continue;
            CrossPanelTreatmentComparison? best = null;
            foreach (var u in untreated)
            {
                var comparison = Compare(
                    t, context.ByRun[t.Run.RunId], context.PanelCells(t.Run.PanelId), context.PanelName(t.Run.PanelId),
                    u, context.ByRun[u.Run.RunId], context.PanelCells(u.Run.PanelId), context.PanelName(u.Run.PanelId),
                    suspectedAntigens);
                if (comparison.Pairs.Count == 0) continue;
                if (best == null || comparison.Pairs.Count > best.Pairs.Count) best = comparison;
            }
            if (best != null) comparisons[t.Run.RunId] = best;
        }
        return comparisons;
    }

    /// <summary>Matches the cells of two runs on different panels and counts the per-antigen effect.</summary>
    public static CrossPanelTreatmentComparison Compare(
        RunContext treated, IReadOnlyList<Reaction> treatedReactions, IReadOnlyList<PanelCell> treatedCells, string treatedPanelName,
        RunContext untreated, IReadOnlyList<Reaction> untreatedReactions, IReadOnlyList<PanelCell> untreatedCells, string untreatedPanelName,
        IEnumerable<string> suspectedAntigens)
    {
        var tRx = ByCell(treatedReactions);
        var uRx = ByCell(untreatedReactions);
        var tCells = treatedCells.Where(c => tRx.ContainsKey(c.CellNumber)).ToList();
        var uCells = untreatedCells.Where(c => uRx.ContainsKey(c.CellNumber)).ToList();

        var candidates = new List<(PanelCell T, PanelCell U, int Agree, int Compared, List<string> Disagree, int TIndex)>();
        for (var i = 0; i < tCells.Count; i++)
        {
            foreach (var u in uCells)
            {
                var (agree, compared, disagree) = ProfileAgreement(tCells[i], u);
                if (compared < MinimumComparedAntigens || disagree.Count > MaximumDisagreeingAntigens) continue;
                candidates.Add((tCells[i], u, agree, compared, disagree, i));
            }
        }

        var usedT = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedU = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pairs = new List<CrossPanelCellPair>();
        foreach (var c in candidates
                     .OrderBy(c => c.Disagree.Count)
                     .ThenByDescending(c => c.Agree)
                     .ThenBy(c => c.TIndex))
        {
            if (usedT.Contains(c.T.CellNumber) || usedU.Contains(c.U.CellNumber)) continue;
            usedT.Add(c.T.CellNumber);
            usedU.Add(c.U.CellNumber);
            pairs.Add(new CrossPanelCellPair
            {
                TreatedCell = c.T.CellNumber,
                UntreatedCell = c.U.CellNumber,
                AgreeingAntigens = c.Agree,
                ComparedAntigens = c.Compared,
                DisagreeingAntigens = c.Disagree,
                TreatedReactive = treated.IsPositive(tRx[c.T.CellNumber]),
                UntreatedReactive = untreated.IsPositive(uRx[c.U.CellNumber]),
            });
        }
        pairs = pairs.OrderBy(p => CellOrder(p.TreatedCell)).ThenBy(p => p.TreatedCell, StringComparer.OrdinalIgnoreCase).ToList();

        var comparison = new CrossPanelTreatmentComparison
        {
            TreatedRunId = treated.Run.RunId,
            TreatedLabel = treated.Run.DisplayLabel,
            TreatedPanelId = treated.Run.PanelId,
            TreatedPanelName = treatedPanelName,
            UntreatedRunId = untreated.Run.RunId,
            UntreatedLabel = untreated.Run.DisplayLabel,
            UntreatedPanelId = untreated.Run.PanelId,
            UntreatedPanelName = untreatedPanelName,
            Treatment = AntigenTreatmentEffects.GetDisplayName(treated.Run.CellTreatment),
            Pairs = pairs,
            UnmatchedTreatedCells = tCells.Where(c => !usedT.Contains(c.CellNumber))
                .Select(c => c.CellNumber).OrderBy(CellOrder).ToList(),
        };
        if (pairs.Count == 0) return comparison;

        var tByNumber = tCells.ToDictionary(c => c.CellNumber, StringComparer.OrdinalIgnoreCase);
        var uByNumber = uCells.ToDictionary(c => c.CellNumber, StringComparer.OrdinalIgnoreCase);
        var antigens = new List<string>();
        foreach (var ag in suspectedAntigens.Concat(AntigenConstants.Antigens))
        {
            if (antigens.Contains(ag, StringComparer.Ordinal)) continue;
            var effect = AntigenTreatmentEffects.GetCellEffect(treated.Run.CellTreatment, ag);
            var suspected = suspectedAntigens.Contains(ag, StringComparer.Ordinal);
            if (!suspected && effect is not (AntigenEffect.Destroyed or AntigenEffect.Enhanced)) continue;
            antigens.Add(ag);
        }
        foreach (var ag in antigens)
        {
            var e = new CrossPanelAntigenEffect
            {
                Antigen = ag,
                ExpectedEffect = AntigenTreatmentEffects.GetCellEffect(treated.Run.CellTreatment, ag) switch
                {
                    AntigenEffect.Destroyed => "destroyed",
                    AntigenEffect.Enhanced => "enhanced",
                    AntigenEffect.Weakened => "weakened",
                    _ => "not affected",
                },
            };
            foreach (var p in pairs)
            {
                if (!tByNumber[p.TreatedCell].IsAntigenPositive(ag) || !uByNumber[p.UntreatedCell].IsAntigenPositive(ag)) continue;
                if (p.UntreatedReactive && !p.TreatedReactive) e.Lost++;
                else if (!p.UntreatedReactive && p.TreatedReactive) e.Gained++;
                else if (p.UntreatedReactive) e.Persisted++;
                else e.BothNonreactive++;
            }
            var informative = e.Lost + e.Gained + e.Persisted;
            if (informative == 0) continue;
            e.Effect = informative < MinimumPairsForEffect ? "too few cells"
                : e.Lost >= MinimumPairsForEffect && e.Persisted == 0 && e.Gained == 0 ? "abolished"
                : e.Gained >= MinimumPairsForEffect && e.Lost == 0 ? "enhanced"
                : e.Persisted >= MinimumPairsForEffect && e.Lost == 0 && e.Gained == 0 ? "unchanged"
                : "mixed";
            e.Explanation =
                $"{ag}: {e.Lost} lost, {e.Gained} gained, {e.Persisted} stayed reactive over matched pairs of {ag}+ cells " +
                $"({e.Effect}; {comparison.Treatment} is known to leave {ag} {e.ExpectedEffect}).";
            comparison.AntigenEffects.Add(e);
        }

        var minAgree = pairs.Min(p => p.ComparedAntigens == 0 ? 0 : p.AgreeingAntigens / (double)p.ComparedAntigens);
        comparison.Summary =
            $"{treated.Run.DisplayLabel} ({treatedPanelName}) was compared with untreated {untreated.Run.DisplayLabel} on a different panel " +
            $"({untreatedPanelName}): {pairs.Count} cell pair(s) matched by antigen profile " +
            $"({string.Join(", ", pairs.Select(p => $"{p.UntreatedCell}→{p.TreatedCell} {p.AgreeingAntigens}/{p.ComparedAntigens}"))}; " +
            $"lowest agreement {minAgree:P0})" +
            (comparison.UnmatchedTreatedCells.Count > 0
                ? $"; treated cell(s) {string.Join(", ", comparison.UnmatchedTreatedCells)} had no close match and were left out"
                : "") +
            ". Matched cells are different donors with similar typing, so untyped antigens may differ. Not a diagnosis.";
        return comparison;
    }

    /// <summary>
    /// The untreated reactions re-keyed by the treated cell number they were matched to, so the
    /// same-panel comparison code can run unchanged on a cross-panel pair.
    /// </summary>
    public static Dictionary<string, Reaction> UntreatedByTreatedCell(
        CrossPanelTreatmentComparison comparison, IReadOnlyList<Reaction> untreatedReactions)
    {
        var byCell = ByCell(untreatedReactions);
        var map = new Dictionary<string, Reaction>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in comparison.Pairs)
            if (byCell.TryGetValue(p.UntreatedCell, out var rxn)) map[p.TreatedCell] = rxn;
        return map;
    }

    /// <summary>Antigens typed + or − on both cells: how many agree, how many were compared, which differ.</summary>
    public static (int Agree, int Compared, List<string> Disagree) ProfileAgreement(PanelCell a, PanelCell b)
    {
        int agree = 0, compared = 0;
        var disagree = new List<string>();
        foreach (var ag in AntigenConstants.AllKnownAntigens)
        {
            var va = Sign(a, ag);
            var vb = Sign(b, ag);
            if (va == null || vb == null) continue;
            compared++;
            if (va == vb) agree++;
            else disagree.Add(ag);
        }
        return (agree, compared, disagree);
    }

    /// <summary>
    /// Rewrites the comparison notes added from index <paramref name="from"/> for a cross-panel pair:
    /// names the other panel instead of "the same panel" and lists the matched cells and their match
    /// quality. Does nothing for a same-panel comparison.
    /// </summary>
    public static void Annotate(List<ReactionPatternNote> notes, int from, CrossPanelTreatmentComparison? cross)
    {
        if (cross == null) return;
        var pairs = string.Join(", ", cross.Pairs.Select(p => $"{p.UntreatedCell}→{p.TreatedCell} ({p.AgreeingAntigens}/{p.ComparedAntigens} antigens agree)"));
        var clause =
            $"Cells were paired across panels by antigen profile (untreated {cross.UntreatedPanelName} cell → treated {cross.TreatedPanelName} cell: {pairs}); " +
            "cell numbers above are the treated panel's. ";
        if (cross.UnmatchedTreatedCells.Count > 0)
            clause += $"Treated cell(s) {string.Join(", ", cross.UnmatchedTreatedCells)} had no close antigen match and were left out. ";
        for (var i = from; i < notes.Count; i++)
        {
            var text = notes[i].Explanation.Replace(
                "with an untreated run on the same panel",
                $"with an untreated run on a different panel ({cross.UntreatedPanelName}), cells matched by antigen profile",
                StringComparison.Ordinal);
            const string marker = "Not a diagnosis.";
            var idx = text.IndexOf(marker, StringComparison.Ordinal);
            notes[i].Explanation = idx >= 0 ? text.Insert(idx, clause) : text.TrimEnd() + " " + clause.TrimEnd();
        }
    }

    /// <summary>True for antigen-positive, false for typed negative, null for untyped, NT or unclear.</summary>
    private static bool? Sign(PanelCell cell, string antigen)
    {
        if (!cell.HasTypedAntigen(antigen)) return null;
        if (cell.IsAntigenPositive(antigen)) return true;
        return cell.GetAntigen(antigen) is "-" or "0" ? false : null;
    }

    private static Dictionary<string, Reaction> ByCell(IEnumerable<Reaction> reactions)
    {
        var dict = new Dictionary<string, Reaction>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in reactions)
            if (!string.Equals(r.CellNumber, "AC", StringComparison.OrdinalIgnoreCase)) dict[r.CellNumber] = r;
        return dict;
    }

    private static int CellOrder(string cell) => int.TryParse(cell, out var n) ? n : int.MaxValue;
}

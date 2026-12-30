using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Enzyme enhancement as evidence (round 3 #8). Ficin and papain make Rh, Kidd, Lewis, P1 and I
/// antigens react more strongly, so for such an antigen:
/// <list type="bullet">
/// <item>a cell nonreactive untreated but reactive after ficin or papain is evidence <i>for</i> the
/// antibody and against the untreated rule-out on that cell ("enhanced");</item>
/// <item>a homozygous (full-expression) cell nonreactive after ficin or papain is a stronger rule-out
/// than an untreated one ("enzyme rule-out"), for the antigens the treatment table marks as enhanced.</item>
/// </list>
/// The untreated and treated cells are paired as the same cell (same panel and cell number), the same
/// donor (<see cref="DonorIdentity"/>), or, for a treated run with no untreated run of its own panel, a
/// cell of another panel matched by antigen profile (<see cref="CrossPanelTreatmentPairing"/>). Only the
/// same-cell and same-donor pairs change the likelihood; a profile match is reported as supporting
/// evidence. Evidence for review, not a diagnosis.
/// </summary>
/// <remarks>
/// Lewis antigens are enhanced by enzymes in the AABB Technical Manual, but the treatment table treats
/// Lea and Leb as destroyed for rule-out gating (their expression varies), so a Lewis cell nonreactive
/// after enzyme treatment is never a rule-out here; only "nonreactive untreated, reactive after enzyme"
/// is read for them. I is not on most panels and is read the same way when typed.
/// </remarks>
public static class EnzymeEnhancementEvidence
{
    /// <summary>Antigens read as enhanced for evidence: those the table marks Enhanced, plus Lea, Leb and I.</summary>
    private static readonly HashSet<string> EvidenceOnlyEnhanced = new(StringComparer.Ordinal) { "Lea", "Leb", "I" };

    /// <summary>True when ficin or papain is expected to make <paramref name="antigen"/> react more strongly.</summary>
    public static bool IsEnhanced(string antigen) =>
        EvidenceOnlyEnhanced.Contains(antigen)
        || AntigenTreatmentEffects.GetCellEffect(CellTreatment.Ficin, antigen) == AntigenEffect.Enhanced;

    /// <summary>True when a nonreactive enzyme-treated full-expression cell is a stronger rule-out for <paramref name="antigen"/>.</summary>
    public static bool EnzymeRuleoutIsStronger(string antigen) =>
        AntigenTreatmentEffects.GetCellEffect(CellTreatment.Ficin, antigen) == AntigenEffect.Enhanced;

    public static List<EnzymeEnhancementObservation> Find(AnalysisContext context, string antigen)
    {
        var found = new List<EnzymeEnhancementObservation>();
        if (!IsEnhanced(antigen)) return found;
        var antibody = "anti-" + antigen;
        var runs = context.ScoringByRun;
        var enzyme = context.Contexts.Values.Where(c => c.IsEnzymeTreated && runs.ContainsKey(c.Run.RunId)
                                                         && !context.ExcludedFromOrdinaryScores(c, antibody)).ToList();
        if (enzyme.Count == 0) return found;
        var untreated = context.Contexts.Values.Where(c => c.Run.IsUntreated && runs.ContainsKey(c.Run.RunId)
                                                            && !context.ExcludedFromOrdinaryScores(c, antibody)).ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var t in enzyme)
        {
            var tCells = context.CellsByNumber(t.Run.PanelId);
            var tByCell = runs[t.Run.RunId].Where(r => r.CellNumber != "AC")
                .GroupBy(r => r.CellNumber, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            // A full-expression cell nonreactive after enzyme treatment: a stronger rule-out.
            if (EnzymeRuleoutIsStronger(antigen))
            {
                foreach (var (number, rxn) in tByCell)
                {
                    if (!tCells.TryGetValue(number, out var cell) || !cell.HasTypedAntigen(antigen)) continue;
                    if (!AntigenExpression.IsFullExpression(cell, antigen) || !t.IsNegative(rxn)) continue;
                    var label = CellLabel(context, t, number);
                    if (!seen.Add("R|" + label)) continue;
                    found.Add(new EnzymeEnhancementObservation
                    {
                        Antibody = antibody, Antigen = antigen, Kind = EnzymeEnhancementObservation.EnzymeRuleoutKind,
                        TreatedCell = label, Pairing = "enzyme-treated",
                        Explanation = $"{label} ({Zygosity(antigen)}) is nonreactive after {t.Run.CellTreatment}, which enhances {antigen}: a stronger rule-out of {antibody} than an untreated cell.",
                    });
                }
            }

            // Nonreactive untreated, reactive after enzyme treatment.
            foreach (var u in untreated)
            {
                var uCells = context.CellsByNumber(u.Run.PanelId);
                foreach (var urxn in runs[u.Run.RunId])
                {
                    if (urxn.CellNumber == "AC" || !uCells.TryGetValue(urxn.CellNumber, out var ucell)) continue;
                    if (ucell.GetAntigen(antigen) != "+" || !u.IsNegative(urxn)) continue;
                    string? pairing = null;
                    Reaction? trxn = null;
                    if (u.Run.PanelId == t.Run.PanelId && tByCell.TryGetValue(urxn.CellNumber, out var same))
                    {
                        pairing = "same cell";
                        trxn = same;
                    }
                    else if (u.Run.PanelId != t.Run.PanelId)
                    {
                        var donor = context.DonorKey(u.Run.PanelId, ucell);
                        foreach (var (number, rxn) in tByCell)
                        {
                            if (!tCells.TryGetValue(number, out var tc)) continue;
                            if (!string.Equals(context.DonorKey(t.Run.PanelId, tc), donor, StringComparison.Ordinal)) continue;
                            pairing = "same donor";
                            trxn = rxn;
                            break;
                        }
                    }
                    if (trxn == null || !t.IsPositive(trxn)) continue;
                    if (Enhanced(context, antibody, antigen, u, urxn.CellNumber, t, trxn.CellNumber, pairing!,
                            context.DonorKey(u.Run.PanelId, ucell), seen) is { } same2)
                        found.Add(same2);
                }
            }
        }

        // A treated run with no untreated run of its own panel: cells of another panel matched by antigen profile.
        var comparisons = context.CrossPanelComparisons.Count > 0 ? context.CrossPanelComparisons : CrossPanelTreatmentPairing.Build(context);
        foreach (var (treatedRunId, cmp) in comparisons)
        {
            if (!context.Contexts.TryGetValue(treatedRunId, out var t) || !t.IsEnzymeTreated) continue;
            if (!context.Contexts.TryGetValue(cmp.UntreatedRunId, out var u)) continue;
            if (!runs.TryGetValue(treatedRunId, out var tRx) || !runs.TryGetValue(cmp.UntreatedRunId, out var uRx)) continue;
            var tCells = context.CellsByNumber(t.Run.PanelId);
            var uCells = context.CellsByNumber(u.Run.PanelId);
            foreach (var pair in cmp.Pairs)
            {
                if (!tCells.TryGetValue(pair.TreatedCell, out var tc) || !uCells.TryGetValue(pair.UntreatedCell, out var uc)) continue;
                if (tc.GetAntigen(antigen) != "+" || uc.GetAntigen(antigen) != "+") continue;
                var trxn = tRx.FirstOrDefault(r => string.Equals(r.CellNumber, pair.TreatedCell, StringComparison.OrdinalIgnoreCase));
                var urxn = uRx.FirstOrDefault(r => string.Equals(r.CellNumber, pair.UntreatedCell, StringComparison.OrdinalIgnoreCase));
                if (trxn == null || urxn == null || !u.IsNegative(urxn) || !t.IsPositive(trxn)) continue;
                if (Enhanced(context, antibody, antigen, u, pair.UntreatedCell, t, pair.TreatedCell,
                        "matched by antigen profile", donorKey: string.Empty, seen) is { } matched)
                    found.Add(matched);
            }
        }
        return found;
    }

    private static EnzymeEnhancementObservation? Enhanced(AnalysisContext context, string antibody, string antigen,
        RunContext u, string uCell, RunContext t, string tCell, string pairing, string donorKey, HashSet<string> seen)
    {
        var uLabel = CellLabel(context, u, uCell);
        var tLabel = CellLabel(context, t, tCell);
        if (!seen.Add("E|" + uLabel + "|" + tLabel)) return null;
        return new EnzymeEnhancementObservation
        {
            Antibody = antibody, Antigen = antigen, Kind = EnzymeEnhancementObservation.EnhancedKind,
            UntreatedCell = uLabel, TreatedCell = tLabel, Pairing = pairing,
            UntreatedDonorKey = donorKey, UntreatedRunId = u.Run.RunId, UntreatedCellNumber = uCell,
            Explanation = $"{uLabel} is nonreactive untreated but {tLabel} ({pairing}) reacts after {t.Run.CellTreatment}, " +
                          $"which enhances {antigen}: evidence for {antibody} and against the untreated rule-out on that cell.",
        };
    }

    private static string CellLabel(AnalysisContext context, RunContext ctx, string cellNumber) =>
        string.IsNullOrWhiteSpace(ctx.Run.DisplayLabel)
            ? $"{context.PanelName(ctx.Run.PanelId)} cell {cellNumber}"
            : $"{context.PanelName(ctx.Run.PanelId)} cell {cellNumber} ({ctx.Run.DisplayLabel})";

    private static string Zygosity(string antigen) =>
        AntigenExpression.HasDosage(antigen) ? "homozygous" : "antigen-positive";
}

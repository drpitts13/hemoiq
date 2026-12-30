using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// Stage 13. For pairs among the top five suspected antibodies (and the members of the
/// multiple-antibody solver's set), counts reactive cells explained by both antigens, by one, or
/// by neither. A pair with shared support whose explained share exceeds 0.5 is reported as a
/// possible combination, highest score first.
/// </summary>
/// <remarks>
/// Round 3 #16: the common combinations (anti-D + anti-C, D + E, c + E, e + C, Fya + Fyb,
/// Jka + Jkb, M + N, Lea + Leb) get their own expected-pattern check, whether every reactive cell
/// carries one of the two antigens and every nonreactive cell lacks both, and a plain-language note
/// on how to tell the pair apart (<see cref="AntibodyCombination.SeparationNote"/>). The solver gives
/// the common Rh pairs a lower combined prior (<see cref="MultipleAntibodySolverStage.CommonRhPairs"/>).
/// </remarks>
public sealed class AntibodyCombinationStage : IAnalysisStage
{
    public string Name => "AntibodyCombinations";

    /// <summary>How to tell each common combination apart (#16), keyed by the antigen pair in either order.</summary>
    public static readonly IReadOnlyDictionary<(string, string), string> SeparationNotes =
        new Dictionary<(string, string), string>
        {
            [("D", "C")] = "Anti-D + anti-C (common together; the picture of anti-G too): r'r (D- C+) cells show anti-C alone and " +
                           "R0r or R2R2 (D+ C-) cells show anti-D alone. If both appear, consider anti-G: adsorption and elution " +
                           "with r'r and R0r cells separate anti-G from anti-D + anti-C.",
            [("D", "E")] = "Anti-D + anti-E: r''r (D- E+) cells show anti-E alone and R0r or R1R1 (D+ E-) cells show anti-D alone.",
            [("c", "E")] = "Anti-c + anti-E (common in R1R1 patients): c+ E- cells (rr, R1r) show anti-c alone; E+ c- cells are rare " +
                           "(R1Rz, RzRz) but separate anti-E. A patient typing c- E- supports both.",
            [("e", "C")] = "Anti-e + anti-C (seen in R2R2 patients): e+ C- cells (rr, R2r) show anti-e alone; C+ e- cells are rare " +
                           "(RzRz, R1Rz) but separate anti-C. A patient typing C- e- supports both.",
            [("Fya", "Fyb")] = "Anti-Fya + anti-Fyb: every Fy(a+) or Fy(b+) cell reacts and only Fy(a-b-) cells are nonreactive. " +
                               "Ficin or papain destroys both antigens, so enzyme-treated cells are nonreactive; type the patient for Fya and Fyb.",
            [("Jka", "Jkb")] = "Anti-Jka + anti-Jkb: only Jk(a-b-) cells are nonreactive. A Jk(a-b-) patient more often makes anti-Jk3, " +
                               "which looks the same; Jk(a-b-) cells and the patient's typing (or urea lysis) help separate them.",
            [("M", "N")] = "Anti-M + anti-N: both are often cold-reacting and both antigens are destroyed by ficin or papain. " +
                           "Homozygous M+N- and M-N+ cells, and a prewarmed test, separate them and show whether either reacts at 37 °C or AHG.",
            [("Lea", "Leb")] = "Anti-Lea + anti-Leb (common in Le(a-b-) patients): only Le(a-b-) cells are nonreactive. Neutralization with " +
                               "Lewis substance or saliva separates them; both are usually clinically insignificant unless reactive at 37 °C or AHG.",
        };

    /// <summary>The separation note of a common combination, or null.</summary>
    public static string? SeparationNoteFor(string ag1, string ag2) =>
        SeparationNotes.TryGetValue((ag1, ag2), out var n) || SeparationNotes.TryGetValue((ag2, ag1), out n) ? n : null;

    public string Execute(AnalysisContext context)
    {
        context.Combinations = DetectAntibodyCombinations(context);
        var common = context.Combinations.Count(c => c.CommonPattern);
        return context.Combinations.Count == 0
            ? "no combination"
            : $"{context.Combinations.Count} combination(s); best {string.Join(" + ", context.Combinations[0].Antibodies)}" +
              (common > 0 ? $"; {common} common pattern(s)" : string.Empty);
    }

    private static List<AntibodyCombination> DetectAntibodyCombinations(AnalysisContext context)
    {
        var combos = new List<AntibodyCombination>();
        var suspected = context.Suspected;
        if (suspected.Count < 2) return combos;

        var top = suspected.OrderByDescending(x => x.Value).Take(5).ToList();
        // The solver's set members take part even when other suspects outrank them (#16).
        if (context.AntibodySolution is { Applied: true } solution)
            foreach (var member in solution.Antibodies)
                if (suspected.TryGetValue(member, out var p) && top.All(t => t.Key != member))
                    top.Add(new KeyValuePair<string, double>(member, p));

        for (int i = 0; i < top.Count; i++)
        {
            for (int j = i + 1; j < top.Count; j++)
            {
                var (ab1, p1) = top[i];
                var (ab2, p2) = top[j];
                var ag1 = ab1.Replace("anti-", "");
                var ag2 = ab2.Replace("anti-", "");
                if (!AntigenConstants.IsKnown(ag1) ||
                    !AntigenConstants.IsKnown(ag2)) continue;

                int both = 0, ab1only = 0, ab2only = 0, neither = 0, nonreactiveWithEither = 0, nonreactive = 0;
                foreach (var (runId, runReactions) in context.ByRun)
                {
                    if (!context.Contexts.TryGetValue(runId, out var ctx)) continue;
                    if (!ctx.TypesAntigen(ag1) || !ctx.TypesAntigen(ag2)) continue;
                    if (context.ExcludedFromOrdinaryScores(ctx, ab1)
                        || context.ExcludedFromOrdinaryScores(ctx, ab2))
                        continue;
                    var cellDict = context.CellsByNumber(ctx.Run.PanelId);
                    foreach (var rxn in runReactions)
                    {
                        if (rxn.CellNumber == "AC") continue;
                        if (!cellDict.TryGetValue(rxn.CellNumber, out var cell)) continue;
                        bool h1 = ctx.IsAntigenPresent(cell, ag1);
                        bool h2 = ctx.IsAntigenPresent(cell, ag2);
                        if (ctx.IsNegative(rxn))
                        {
                            nonreactive++;
                            if (h1 || h2) nonreactiveWithEither++;
                        }
                        if (!ctx.IsPositive(rxn)) continue;
                        if (h1 && h2) both++;
                        else if (h1) ab1only++;
                        else if (h2) ab2only++;
                        else neither++;
                    }
                }
                int totalPos = both + ab1only + ab2only + neither;
                if (totalPos <= 0 || both == 0) continue;
                double score = Math.Round((double)(both + ab1only + ab2only) / totalPos, 3);
                if (score <= 0.5) continue;
                var note = SeparationNoteFor(ag1, ag2);
                var combo = new AntibodyCombination
                {
                    Antibodies = new() { ab1, ab2 },
                    Probabilities = new() { p1, p2 },
                    BothSupport = both,
                    Ab1Only = ab1only,
                    Ab2Only = ab2only,
                    Neither = neither,
                    CombinationScore = score,
                    CommonPattern = note != null,
                };
                if (note != null)
                {
                    // The expected pattern of the pair: every reactive cell carries one of the antigens and
                    // every nonreactive cell lacks both.
                    combo.PatternFits = neither == 0 && nonreactive > 0 && nonreactiveWithEither == 0;
                    combo.SeparationNote = (combo.PatternFits
                        ? $"The reactions fit {ab1} + {ab2}: every reactive cell carries {ag1} or {ag2} and every nonreactive cell lacks both. "
                        : $"The reactions fit {ab1} + {ab2} only in part ({neither} reactive cell(s) carry neither antigen, " +
                          $"{nonreactiveWithEither} nonreactive cell(s) carry one). ") + note;
                }
                combos.Add(combo);
            }
        }
        combos.Sort((a, b) => b.CombinationScore.CompareTo(a.CombinationScore));
        return combos;
    }
}

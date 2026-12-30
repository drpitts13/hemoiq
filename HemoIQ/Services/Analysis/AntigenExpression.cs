using HemoIQ.Models;

namespace HemoIQ.Services.Analysis;

/// <summary>
/// How strongly an antigen is expressed on a cell, shared by every stage (round 3 #5): the one list
/// of variable-expression antigens, and full versus partial expression for rule-outs, the
/// identification rule, the solver and the likelihood.
/// </summary>
public static class AntigenExpression
{
    /// <summary>
    /// Antigens whose expression varies so much between donors (and, for Lewis, with age and
    /// pregnancy) that a nonreactive antigen-positive cell is expected with a genuine antibody:
    /// P1, Xga, Lea and Leb. A nonreactive cell is not a conflict for the identification rule, costs
    /// the solver less, and is a weaker rule-out. Before round 3 the identification rule used
    /// {P1, Xga} and the solver {P1, Xga, Lea, Leb}; every stage now uses this list.
    /// </summary>
    public static IReadOnlySet<string> VariableExpressionAntigens { get; } =
        new HashSet<string>(StringComparer.Ordinal) { "P1", "Xga", "Lea", "Leb" };

    public static bool IsVariable(string antigen) => VariableExpressionAntigens.Contains(antigen);

    /// <summary>True when the antigen shows dosage (it has an antithetical partner).</summary>
    public static bool HasDosage(string antigen) => AntigenConstants.AntitheticalPairs.ContainsKey(antigen);

    /// <summary>
    /// Full expression: the cell carries the antigen with a double dose (homozygous, from ++, the
    /// partner typed negative, or the Rh phenotype) or the antigen has no dosage, and the antigen is
    /// not of variable expression. A nonreactive full-expression cell is the strongest rule-out.
    /// </summary>
    public static bool IsFullExpression(PanelCell cell, string antigen) =>
        cell.IsAntigenPositive(antigen) && !IsVariable(antigen) &&
        (!HasDosage(antigen) || cell.IsHomozygousFor(antigen));
}

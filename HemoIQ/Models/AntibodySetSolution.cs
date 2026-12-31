using System.Collections.Generic;
using System.Linq;

namespace HemoIQ.Models
{
    /// <summary>
    /// How far the evidence for one candidate goes. Nothing is ever "confirmed" by the analyzer:
    /// a technologist confirms an identification on the Final ID tab.
    /// </summary>
    public enum IdentificationTier
    {
        /// <summary>Not excluded, but the evidence does not single it out.</summary>
        Possible = 0,
        /// <summary>The evidence points to it, but the identification rule is not met yet (needs selected cells).</summary>
        Probable = 1,
        /// <summary>Meets the identification rule (3 + 3 or the lab's count). Still needs the technologist's confirmation.</summary>
        MeetsRule = 2,
    }

    /// <summary>
    /// The smallest set of antibodies that explains the reactive cells (multiple-antibody solver):
    /// every reactive cell carries an antigen of the set, nonreactive cells conflict as little as
    /// possible, and the reaction strengths fit. Analytical evidence, not a diagnosis.
    /// </summary>
    public class AntibodySetSolution
    {
        /// <summary>The best-fitting set, in order of score.</summary>
        public List<string> Antibodies { get; set; } = new();
        /// <summary>Other sets that fit the cells about as well (selected cells would separate them).</summary>
        public List<List<string>> Alternatives { get; set; } = new();
        /// <summary>Fit cost of the best set (lower is better): unexplained cells, conflicts, strength misfit, set size.</summary>
        public double Cost { get; set; }
        public int ReactiveCells { get; set; }
        /// <summary>Reactive cells carrying no antigen of the set.</summary>
        public List<string> UnexplainedCells { get; set; } = new();
        /// <summary>Nonreactive cells carrying an antigen of the set that should have reacted.</summary>
        public List<string> ConflictingCells { get; set; } = new();
        /// <summary>Cells whose grade the set needs a second antibody for (reaction-strength evidence).</summary>
        public List<string> StrengthEvidence { get; set; } = new();
        /// <summary>Antibodies the solver added to the suspected list.</summary>
        public List<string> Added { get; set; } = new();
        /// <summary>Suspected antibodies ranked below the set, with the reason.</summary>
        public Dictionary<string, string> Demoted { get; set; } = new();
        /// <summary>True when the solver changed the ranking or the suspected list.</summary>
        public bool Applied { get; set; }
        /// <summary>True when the Panreactive / HighPrevalence tags were withdrawn because this set explains the cells.</summary>
        public bool PanreactiveTagWithdrawn { get; set; }
        public string Explanation { get; set; } = string.Empty;

        // ── Round 3 #10-#16 ──────────────────────────────────────────────────

        /// <summary>Total cost of each entry of <see cref="Alternatives"/>, in the same order (#12).</summary>
        public List<double> AlternativeCosts { get; set; } = new();
        /// <summary>
        /// Members of the best set that are ruled out (probably excluded, #13). They are not added to the
        /// suspected list by the solver; the rule-out reconsideration reads them.
        /// </summary>
        public List<string> RuledOutMembers { get; set; } = new();
        /// <summary>
        /// Possibly masked antibodies (#10): every reactive cell carrying the antigen is explained by the set,
        /// but the reaction strengths need the antibody as well. Antibody → the reason.
        /// </summary>
        public Dictionary<string, string> Masked { get; set; } = new();
        /// <summary>How a reactive autocontrol was handled (#14); empty when the autocontrol is nonreactive.</summary>
        public string AutocontrolHandling { get; set; } = string.Empty;
        /// <summary>The additive-strength allowance used (#11): grades a cell with two members' antigens may add.</summary>
        public double CombinationBoostGrades { get; set; }
        /// <summary>Common combinations (#16) in the best set, such as "anti-D + anti-C".</summary>
        public List<string> CommonCombinations { get; set; } = new();

        // ── Round 3 follow-up (B10 review) ──────────────────────────────────

        /// <summary>
        /// Reactive cells the set explains only with antibodies not expected to react in the cell's phases:
        /// a cold-reacting antibody (anti-N, anti-P1, Lewis, anti-Lua) on cells reactive at 37 °C or AHG with
        /// IS/RT read negative, or an IgG antibody on cells reactive only at IS/RT with AHG read negative.
        /// </summary>
        public List<string> PhaseImplausibleCells { get; set; } = new();
        /// <summary>
        /// Why a set with a component Rh antigen was chosen over an equally good set with the compound
        /// (anti-e rather than anti-f beside anti-C); empty when no such choice was made.
        /// </summary>
        public string CompoundNote { get; set; } = string.Empty;

        public bool ExplainsAll => UnexplainedCells.Count == 0;
        public string Display => string.Join(" + ", Antibodies);
    }

    /// <summary>
    /// What is needed to bring one candidate to the identification rule: how many more
    /// antigen-positive reactive and antigen-negative nonreactive cells, and which untested
    /// inventory cells (panel cells or selected-cell vials) supply them.
    /// </summary>
    public class IdentificationGapPlan
    {
        public string Antibody { get; set; } = string.Empty;
        public string Antigen { get; set; } = string.Empty;
        public int Required { get; set; }
        public int PositiveHave { get; set; }
        public int NegativeHave { get; set; }
        public int NeedPositive { get; set; }
        public int NeedNegative { get; set; }
        /// <summary>Untested antigen-positive cells, negative for the other candidates where possible.</summary>
        public List<string> PositiveCells { get; set; } = new();
        /// <summary>Untested antigen-negative cells, negative for the other candidates where possible.</summary>
        public List<string> NegativeCells { get; set; } = new();
        public string Explanation { get; set; } = string.Empty;

        public bool InventoryCovers => PositiveCells.Count >= NeedPositive && NegativeCells.Count >= NeedNegative;
    }

    /// <summary>A guided workup the analysis recommends (high-prevalence, low-incidence). Decision support only.</summary>
    public class WorkupRecommendation
    {
        public const string HighPrevalence = "HighPrevalence";
        public const string LowIncidence = "LowIncidence";

        public string Kind { get; set; } = string.Empty;
        /// <summary>The antibody the data point to, when they allow one to be named.</summary>
        public string? Antibody { get; set; }
        /// <summary>Antigens to test or candidates still possible.</summary>
        public List<string> Antigens { get; set; } = new();
        public List<string> Steps { get; set; } = new();
        /// <summary>Untested inventory cells useful for the workup.</summary>
        public List<string> Cells { get; set; } = new();
        public string Explanation { get; set; } = string.Empty;

        public string StepsDisplay => string.Join(" ", Steps.Select((s, i) => $"{i + 1}. {s}"));
    }
}

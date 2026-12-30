using System.Collections.Generic;

namespace HemoIQ.Models
{
    /// <summary>
    /// The kinds of interference the analysis looks for before rule-outs and scoring (round 3 #23–#25).
    /// They are also the <see cref="ReactionPatternNote.Kind"/> of the pattern note that reports each one.
    /// </summary>
    public static class InterferenceKind
    {
        /// <summary>Cold autoantibody: immediate-spin or room-temperature reactions on most cells and the autocontrol.</summary>
        public const string ColdAutoantibody = "ColdAutoantibody";
        /// <summary>HTLA-like: weak (w+ to 1+) IAT-only reactions, every cell reactive, autocontrol nonreactive.</summary>
        public const string Htla = "HTLAInterference";
        /// <summary>
        /// Rouleaux: immediate-spin and 37 °C reactions on almost every cell and the autocontrol, with the AHG reading
        /// (after washing) nonreactive on the autocontrol and on at least part of the panel.
        /// </summary>
        public const string Rouleaux = "Rouleaux";
        /// <summary>Anti-CD38 (daratumumab, isatuximab): uniform IAT panreactivity, autocontrol and DAT negative or weak.</summary>
        public const string AntiCd38 = "AntiCD38";
        /// <summary>One reactive cell that no suspected antibody explains (round 3 #24): reported only.</summary>
        public const string PossibleFalsePositive = "PossibleFalsePositive";
    }

    /// <summary>
    /// One interference adjustment: which run and cells the rule-out and scoring stages read as
    /// "not read" (neither reactive nor nonreactive), or which run they leave out entirely, and why.
    /// A set-aside cell counts neither as a reactive conflict nor as a rule-out cell. When the lab
    /// has switched the adjustment off in Preferences, the picture is still recorded with
    /// <see cref="Applied"/> false, and every reaction is read as entered.
    /// </summary>
    public sealed class InterferenceAdjustment
    {
        /// <summary>An <see cref="InterferenceKind"/> value.</summary>
        public string Kind { get; set; } = string.Empty;
        public int RunId { get; set; }
        public string RunLabel { get; set; } = string.Empty;
        /// <summary>True when the whole run is left out of rule-outs and scoring (anti-CD38 resolved by DTT).</summary>
        public bool WholeRun { get; set; }
        /// <summary>Cell numbers read as not read (the autocontrol is "AC"); empty for a whole-run adjustment.</summary>
        public List<string> SetAsideCells { get; set; } = new();
        /// <summary>
        /// The phases read as not read on <see cref="SetAsideCells"/> ("IS", "C37", "RT", ...). Empty means every
        /// phase (the whole cell). Rouleaux sets aside only the readings taken before washing, so the AHG reading
        /// stays valid for IgG antibodies.
        /// </summary>
        public List<string> SetAsidePhases { get; set; } = new();
        /// <summary>False when the lab switched this adjustment off: detected and reported, not applied.</summary>
        public bool Applied { get; set; } = true;
        public string Explanation { get; set; } = string.Empty;
    }

    /// <summary>
    /// The passive anti-D assessment (round 3 #26): anti-D within the RhIG window, read for weak and
    /// D-only reactivity. Evidence for review; anti-D stays in the suspected list and every other
    /// antibody is worked up as usual.
    /// </summary>
    public sealed class PassiveAntiDFinding
    {
        /// <summary>"Probably passive anti-D" when the reactions are weak and D-only, otherwise "Possibly passive anti-D".</summary>
        public string Label { get; set; } = string.Empty;
        public bool ProbablyPassive { get; set; }
        /// <summary>Every reactive D+ cell not explained by another suspected antibody is at or below 1+.</summary>
        public bool Weak { get; set; }
        /// <summary>Every reactive cell is D+ (no D− cell reacts).</summary>
        public bool DOnly { get; set; }
        /// <summary>The strongest reaction on those D+ cells, as a grade.</summary>
        public string StrongestGrade { get; set; } = string.Empty;
        /// <summary>Days from the latest RhIG dose to collection.</summary>
        public int DaysSinceRhig { get; set; }
        public string RhigDate { get; set; } = string.Empty;
        public string Explanation { get; set; } = string.Empty;
    }

    /// <summary>Whether an adsorption removed everything it was meant to (round 3 #27).</summary>
    public static class AdsorptionCompleteness
    {
        public const string NotRecorded = "";
        public const string Complete = "complete";
        public const string Incomplete = "incomplete";
        public static readonly IReadOnlyList<string> All = new[] { NotRecorded, Complete, Incomplete };

        public static bool IsValid(string? code) => code == null || code == NotRecorded || code == Complete || code == Incomplete;

        public static string Normalize(string? code) => code is Complete or Incomplete ? code : NotRecorded;
    }

    /// <summary>
    /// What one adsorbed aliquot is expected to have removed and left, from the adsorbing cells'
    /// phenotype (round 3 #27), and how complete the adsorption was. Evidence for review.
    /// </summary>
    public sealed class AdsorptionAssessment
    {
        public int RunId { get; set; }
        public string RunLabel { get; set; } = string.Empty;
        /// <summary>The adsorbing cells' phenotype as recorded (run or linked aliquot), or the fixed R1R1/R2R2/rr profile.</summary>
        public string AdsorbingPhenotype { get; set; } = string.Empty;
        /// <summary>"run", "aliquot", "fixed" (R1R1/R2R2/rr list) or "autologous".</summary>
        public string Source { get; set; } = string.Empty;
        /// <summary>Antibodies whose antigen is on the adsorbing cells: counted as removed.</summary>
        public List<string> Removed { get; set; } = new();
        /// <summary>Antibodies whose antigen the adsorbing cells lack: expected to remain in the aliquot.</summary>
        public List<string> ExpectedToRemain { get; set; } = new();
        /// <summary>An <see cref="AdsorptionCompleteness"/> code as recorded on the run.</summary>
        public string Completeness { get; set; } = AdsorptionCompleteness.NotRecorded;
        /// <summary>Reactive and evaluated cells on the adsorbed aliquot, for the completeness check.</summary>
        public int ReactiveCells { get; set; }
        public int EvaluatedCells { get; set; }
        public string Explanation { get; set; } = string.Empty;
    }
}

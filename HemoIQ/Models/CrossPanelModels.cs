using System.Collections.Generic;

namespace HemoIQ.Models
{
    /// <summary>One treated cell matched with an untreated cell of another panel by antigen profile.</summary>
    public sealed class CrossPanelCellPair
    {
        public string TreatedCell { get; set; } = string.Empty;
        public string UntreatedCell { get; set; } = string.Empty;
        /// <summary>Antigens typed + or − on both cells that have the same value.</summary>
        public int AgreeingAntigens { get; set; }
        /// <summary>Antigens typed + or − on both cells.</summary>
        public int ComparedAntigens { get; set; }
        /// <summary>Antigens typed on both cells with different values (the cells are not identical there).</summary>
        public List<string> DisagreeingAntigens { get; set; } = new();
        public bool UntreatedReactive { get; set; }
        public bool TreatedReactive { get; set; }

        public string MatchQuality => $"{AgreeingAntigens}/{ComparedAntigens} antigens agree";

        public string Change =>
            UntreatedReactive && !TreatedReactive ? "Reactivity lost"
            : !UntreatedReactive && TreatedReactive ? "Reactivity gained"
            : UntreatedReactive ? "Stayed reactive"
            : "Both nonreactive";
    }

    /// <summary>The treatment effect on one antigen, counted over matched pairs whose cells both carry it.</summary>
    public sealed class CrossPanelAntigenEffect
    {
        public string Antigen { get; set; } = string.Empty;
        public int Lost { get; set; }
        public int Gained { get; set; }
        public int Persisted { get; set; }
        public int BothNonreactive { get; set; }
        /// <summary>abolished, enhanced, unchanged, mixed, or too few cells.</summary>
        public string Effect { get; set; } = string.Empty;
        /// <summary>The known effect of the treatment on the antigen: destroyed, enhanced, or not affected.</summary>
        public string ExpectedEffect { get; set; } = string.Empty;
        public string Explanation { get; set; } = string.Empty;
    }

    /// <summary>
    /// A treated run compared with an untreated run on a different panel (another lot or vendor):
    /// cells are matched by antigen profile instead of by cell number. Evidence, not a diagnosis.
    /// </summary>
    public sealed class CrossPanelTreatmentComparison
    {
        public int TreatedRunId { get; set; }
        public string TreatedLabel { get; set; } = string.Empty;
        public int TreatedPanelId { get; set; }
        public string TreatedPanelName { get; set; } = string.Empty;
        public int UntreatedRunId { get; set; }
        public string UntreatedLabel { get; set; } = string.Empty;
        public int UntreatedPanelId { get; set; }
        public string UntreatedPanelName { get; set; } = string.Empty;
        public string Treatment { get; set; } = string.Empty;
        public List<CrossPanelCellPair> Pairs { get; set; } = new();
        /// <summary>Treated cells with no untreated cell of a close enough antigen profile.</summary>
        public List<string> UnmatchedTreatedCells { get; set; } = new();
        public List<CrossPanelAntigenEffect> AntigenEffects { get; set; } = new();
        public string Summary { get; set; } = string.Empty;
    }
}

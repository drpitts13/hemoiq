using HemoIQ.Resources;

namespace HemoIQ.ViewModels
{
    /// <summary>
    /// Standing status for the screen the user is looking at. A line from
    /// another screen is not left in place.
    /// </summary>
    public static class ScreenStatus
    {
        public static string SearchIdle => Strings.ScreenStatus_Msg_SearchAntigenProfile;

        public static string Worklist(int total, int shown)
        {
            if (total == 0)
                return Strings.ScreenStatus_Msg_WorklistClear;
            if (shown == 0)
                return Strings.ScreenStatus_Msg_NoWorklistItemsMatchSelectedFilters;
            if (shown == total)
                return Strings.Format(nameof(Strings.ScreenStatus_Msg_WorklistItemSNeedAttention), shown);
            return Strings.Format(nameof(Strings.ScreenStatus_Msg_WorklistItemSShown), shown, total);
        }

        public static string Specimens(int shown, string? accession) =>
            shown == 0
                ? Strings.ScreenStatus_Msg_NoSpecimensShow
                : string.IsNullOrEmpty(accession)
                    ? Strings.Format(nameof(Strings.ScreenStatus_Msg_SpecimensShown), shown)
                    : Strings.Format(nameof(Strings.ScreenStatus_Msg_SpecimensShownSelected), shown, accession);

        public static string Panels(int shown, string? name, string? lot, string? cell = null)
        {
            if (shown == 0) return Strings.ScreenStatus_Msg_NoPanelsShow;
            if (string.IsNullOrEmpty(name)) return Strings.Format(nameof(Strings.ScreenStatus_Msg_PanelsShown), shown);
            var lotPart = string.IsNullOrEmpty(lot) ? "" : $" ({lot})";
            var cellPart = string.IsNullOrEmpty(cell) ? "" : Strings.Format(nameof(Strings.ScreenStatus_Msg_Cell), cell);
            return Strings.Format(nameof(Strings.ScreenStatus_Msg_PanelsShownSelected), shown, name, lotPart, cellPart);
        }

        public static string Reactions(string? accession, string? panel, string? runLabel, int cells)
        {
            if (string.IsNullOrEmpty(accession) || string.IsNullOrEmpty(panel))
                return Strings.ScreenStatus_Msg_SelectSpecimenPanelEnterReactions;
            var run = string.IsNullOrEmpty(runLabel) ? "" : $" ({runLabel})";
            return Strings.Format(nameof(Strings.ScreenStatus_Msg_ReactionsCells), accession, panel, run, cells);
        }

        public static string Analysis(string? accession, bool analyzed, bool stale, int suspected, int ruledOut)
        {
            if (string.IsNullOrEmpty(accession))
                return Strings.ScreenStatus_Msg_SelectSpecimenReviewAnalysis;
            if (!analyzed)
                return Strings.Format(nameof(Strings.ScreenStatus_Msg_HasNotBeenAnalyzed), accession);
            if (stale)
                return Strings.Format(nameof(Strings.ScreenStatus_Msg_AnalysisStale), accession);
            return Strings.Format(nameof(Strings.ScreenStatus_Msg_SuspectedRuledOut), accession, suspected, ruledOut);
        }

        public static string Reports(string? reportType) =>
            string.IsNullOrEmpty(reportType) ? Strings.ScreenStatus_Msg_Reports : Strings.Format(nameof(Strings.ScreenStatus_Msg_Report), reportType);

        public static string Analytics(string? rangeLabel, int confirmedSpecimens)
        {
            var range = string.IsNullOrEmpty(rangeLabel) ? Strings.ScreenStatus_Msg_AllTime : rangeLabel;
            return Strings.Format(nameof(Strings.ScreenStatus_Msg_AnalyticsConfirmedSpecimenS), range, confirmedSpecimens);
        }

        public static string Search(string? completedStatus, string? selected = null)
        {
            var line = string.IsNullOrEmpty(completedStatus) ? SearchIdle : completedStatus;
            if (string.IsNullOrEmpty(selected)) return line;
            return Strings.Format(nameof(Strings.ScreenStatus_Msg_Selected), line, selected);
        }

        public static string Rules(int count, string? name = null)
        {
            if (count == 0) return Strings.ScreenStatus_Msg_NoRules;
            if (string.IsNullOrEmpty(name)) return Strings.Format(nameof(Strings.ScreenStatus_Msg_Rules), count);
            return Strings.Format(nameof(Strings.ScreenStatus_Msg_RulesSelected), count, name);
        }
    }
}

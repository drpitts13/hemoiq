namespace HemoIQ.ViewModels
{
    /// <summary>
    /// Index of each main-window tab (<see cref="MainViewModel.SelectedTabIndex"/>), in the order of
    /// MainWindow.xaml. Home was added last so the older indexes did not move.
    /// </summary>
    public static class MainTabs
    {
        public const int Worklist = 0;
        public const int Specimens = 1;
        public const int Panels = 2;
        public const int Reactions = 3;
        public const int Analysis = 4;
        public const int Reports = 5;
        public const int Analytics = 6;
        public const int Search = 7;
        public const int Rules = 8;
        public const int Home = 9;

        /// <summary>The tab headers, by index.</summary>
        public static readonly System.Collections.Generic.IReadOnlyList<string> Headers =
            ["Worklist", "Specimens", "Panels", "Reactions", "Analysis", "Reports", "Analytics", "Search", "Rules", "Home"];

        public const int Count = 10;
    }
}

using HemoIQ.Resources;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    public class SearchViewModel : BaseViewModel
    {
        private readonly DatabaseService _db;
        private readonly MainViewModel _main;

        public ObservableCollection<AntigenCriterionRow> Criteria { get; } = new();
        public ObservableCollection<SearchResultRow> Results { get; } = new();
        public IReadOnlyList<string> ZygosityOptions { get; } = AntigenConstants.PositiveZygosityOptions;

        public ICommand SearchCommand { get; }
        public ICommand OpenCommand { get; }
        public ICommand ClearCommand { get; }

        // ── Investigation search ───────────────────────────────────────
        public ObservableCollection<Services.InvestigationSearchRow> InvestigationResults { get; } = new();
        public ICommand InvestigationSearchCommand { get; }
        public ICommand OpenInvestigationCommand { get; }
        /// <summary>Opens the read-only side-by-side comparison of the selected investigation's patient.</summary>
        public ICommand CompareInvestigationCommand { get; }

        // ── Saved investigation searches (per login) ──────────────────
        public ObservableCollection<Services.SavedSearch> SavedSearches { get; } = new();
        public ICommand SaveSearchCommand { get; }
        public ICommand DeleteSearchCommand { get; }

        private Services.SavedSearch? _selectedSavedSearch;
        /// <summary>Choosing a saved search fills the query and dates and runs it.</summary>
        public Services.SavedSearch? SelectedSavedSearch
        {
            get => _selectedSavedSearch;
            set
            {
                if (!SetField(ref _selectedSavedSearch, value) || value == null) return;
                ApplySavedSearch(value, System.DateTime.Today);
            }
        }

        public void ApplySavedSearch(Services.SavedSearch search, System.DateTime today)
        {
            InvestigationQuery = search.Query;
            var (from, to) = search.DateRange(today);
            FromDate = from;
            ToDate = to;
            RunInvestigationSearch();
        }

        public void LoadSavedSearches()
        {
            var keep = _selectedSavedSearch?.Name;
            SavedSearches.Clear();
            foreach (var s in Services.SavedViews.Searches(_session.CurrentLogin)) SavedSearches.Add(s);
            _selectedSavedSearch = SavedSearches.FirstOrDefault(s => s.Name == keep);
            OnPropertyChanged(nameof(SelectedSavedSearch));
        }

        /// <summary>
        /// The current query and dates as a saved search. A range that ends today is saved as
        /// "last N days", so it keeps rolling forward; any other range is saved as fixed dates.
        /// </summary>
        public Services.SavedSearch CurrentSearch(string name, System.DateTime today)
        {
            if (FromDate is { } f && ToDate is { } t && t.Date == today.Date && f.Date < t.Date)
                return new Services.SavedSearch(name, InvestigationQuery, LastDays: (t.Date - f.Date).Days);
            return new Services.SavedSearch(name, InvestigationQuery, null,
                FromDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                ToDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        }

        private void SaveSearch()
        {
            if (string.IsNullOrWhiteSpace(InvestigationQuery) && FromDate == null && ToDate == null)
            {
                InvestigationMessage = Strings.Search_Msg_EnterSearchTextDateRangeBefore;
                return;
            }
            var name = Views.Dialogs.NamePromptDialog.Ask(Strings.Search_Msg_SaveSearch,
                Strings.Search_Msg_NameSearchSavedYourLoginDate,
                _selectedSavedSearch?.Name ?? InvestigationQuery.Trim());
            if (name == null) return;
            try
            {
                Services.SavedViews.SaveSearch(_session.CurrentLogin, CurrentSearch(name, System.DateTime.Today));
            }
            catch (System.Exception ex) when (ex is System.ArgumentException or System.IO.IOException or System.UnauthorizedAccessException)
            {
                InvestigationMessage = ex.Message;
                return;
            }
            LoadSavedSearches();
            _selectedSavedSearch = SavedSearches.FirstOrDefault(s => string.Equals(s.Name, name.Trim(), System.StringComparison.OrdinalIgnoreCase));
            OnPropertyChanged(nameof(SelectedSavedSearch));
            InvestigationMessage = Strings.Format(nameof(Strings.Search_Msg_SavedSearch), name.Trim());
        }

        private void DeleteSearch()
        {
            if (_selectedSavedSearch is not { } search) return;
            if (System.Windows.MessageBox.Show(Strings.Format(nameof(Strings.Search_Msg_DeleteSavedSearch), search.Name), Strings.Search_Msg_DeleteSearch,
                    System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes) return;
            Services.SavedViews.DeleteSearch(_session.CurrentLogin, search.Name);
            _selectedSavedSearch = null;
            LoadSavedSearches();
            InvestigationMessage = Strings.Format(nameof(Strings.Search_Msg_DeletedSavedSearch), search.Name);
        }

        private string _investigationQuery = string.Empty;
        public string InvestigationQuery
        {
            get => _investigationQuery;
            set => SetField(ref _investigationQuery, value);
        }

        private System.DateTime? _fromDate;
        public System.DateTime? FromDate
        {
            get => _fromDate;
            set => SetField(ref _fromDate, value);
        }

        private System.DateTime? _toDate;
        public System.DateTime? ToDate
        {
            get => _toDate;
            set => SetField(ref _toDate, value);
        }

        private Services.InvestigationSearchRow? _selectedInvestigation;
        public Services.InvestigationSearchRow? SelectedInvestigation
        {
            get => _selectedInvestigation;
            set => SetField(ref _selectedInvestigation, value);
        }

        private string _investigationMessage = Strings.Search_Msg_SearchAccessionMRNPatientNameDOB;
        public string InvestigationMessage
        {
            get => _investigationMessage;
            private set => SetField(ref _investigationMessage, value);
        }

        /// <summary>Runs the investigation search now, on the calling thread.</summary>
        public void RunInvestigationSearch()
        {
            if (!ValidateInvestigationSearch()) return;
            ShowInvestigationResults(Services.InvestigationSearch.Search(_db, InvestigationQuery, FromDate, ToDate));
        }

        /// <summary>
        /// The Search button: the search (it reads every specimen and patient) runs on a background
        /// thread; the results fill in on the UI thread.
        /// </summary>
        public async System.Threading.Tasks.Task RunInvestigationSearchAsync()
        {
            if (!ValidateInvestigationSearch()) return;
            var (query, from, to) = (InvestigationQuery, FromDate, ToDate);
            var rows = await RunBusyAsync(Strings.Search_Msg_SearchingInvestigations,
                () => Services.InvestigationSearch.Search(_db, query, from, to), _main);
            ShowInvestigationResults(rows);
        }

        private bool ValidateInvestigationSearch()
        {
            InvestigationResults.Clear();
            if (string.IsNullOrWhiteSpace(InvestigationQuery) && FromDate == null && ToDate == null)
            {
                InvestigationMessage = Strings.Search_Msg_EnterSearchTextDateRange;
                return false;
            }
            if (FromDate != null && ToDate != null && FromDate > ToDate)
            {
                InvestigationMessage = Strings.Search_Msg_DateAfterDate;
                return false;
            }
            return true;
        }

        private void ShowInvestigationResults(IEnumerable<Services.InvestigationSearchRow> rows)
        {
            InvestigationResults.Clear();
            foreach (var row in rows)
                InvestigationResults.Add(row);
            InvestigationMessage = InvestigationResults.Count == 0
                ? Strings.Search_Msg_NoInvestigationsMatch
                : Strings.Format(nameof(Strings.Search_Msg_InvestigationSNewestFirstDoubleClick), InvestigationResults.Count);
            _main.SetStatus(InvestigationMessage);
        }

        private void OpenInvestigation()
        {
            if (SelectedInvestigation == null) return;
            _main.NavigateToWorklistItem(new WorklistItem
            {
                AccessionNumber = SelectedInvestigation.Accession,
                TargetTab = "Specimens",
            });
        }

        private string? _completedStatus;

        private SearchResultRow? _selectedResult;
        public SearchResultRow? SelectedResult
        {
            get => _selectedResult;
            set
            {
                var previous = ResultKey(_selectedResult);
                if (!SetField(ref _selectedResult, value)) return;
                if (_main.SelectedTabIndex == 7 && previous != ResultKey(_selectedResult))
                    AnnounceStatus();
                CommandManager.InvalidateRequerySuggested();
            }
        }

        private string _selectedZygosity = AntigenConstants.ZygosityBoth;
        public string SelectedZygosity
        {
            get => _selectedZygosity;
            set => SetField(ref _selectedZygosity, value);
        }

        /// <summary>Who is using the application; change commands are disabled while it may not record.</summary>
        private readonly ISessionContext _session;

        /// <param name="session">The session; the database's session when null.</param>
        public SearchViewModel(DatabaseService db, MainViewModel main, ISessionContext? session = null)
        {
            _db = db;
            _session = session ?? db.Session;
            _main = main;

            foreach (var ag in AntigenConstants.AllKnownAntigens)
                Criteria.Add(new AntigenCriterionRow(ag));

            SearchCommand = new RelayCommand(RunSearch);
            InvestigationSearchCommand = new AsyncRelayCommand(RunInvestigationSearchAsync, () => IsNotBusy);
            OpenInvestigationCommand = new RelayCommand(OpenInvestigation, () => SelectedInvestigation != null);
            CompareInvestigationCommand = new RelayCommand(() =>
            {
                if (SelectedInvestigation is { } row && _db.GetSpecimen(row.Accession) is { } s)
                    SpecimensViewModel.OpenComparison(_db, s);
            }, () => SelectedInvestigation != null);
            OpenCommand = new RelayCommand(OpenSelected, () => SelectedResult != null);
            ClearCommand = new RelayCommand(ClearCriteria);
            SaveSearchCommand = new RelayCommand(SaveSearch);
            DeleteSearchCommand = new RelayCommand(DeleteSearch, () => _selectedSavedSearch != null);
            LoadSavedSearches();
        }

        public void OpenResult(SearchResultRow row) =>
            _main.OpenPanel(row.PanelId, row.CellNumber, LastActiveAntigen(Criteria), ActiveAntigens(Criteria));

        /// <summary>
        /// The first antigen the search is actually filtering on, in the
        /// order the criteria are shown. Any is ignored.
        /// </summary>
        public static string? FirstActiveAntigen(IEnumerable<AntigenCriterionRow> criteria)
        {
            foreach (var criterion in criteria)
            {
                if (criterion.Selected is "+" or "-")
                    return criterion.Antigen;
            }
            return null;
        }

        /// <summary>
        /// The last antigen the search is actually filtering on, in the
        /// order the criteria are shown. Any is ignored. The results grid
        /// scrolls this column into view so a later criterion is not left
        /// off the row.
        /// </summary>
        public static string? LastActiveAntigen(IEnumerable<AntigenCriterionRow> criteria)
        {
            string? last = null;
            foreach (var criterion in criteria)
            {
                if (criterion.Selected is "+" or "-")
                    last = criterion.Antigen;
            }
            return last;
        }

        /// <summary>
        /// Every antigen the search is filtering on, in the order the
        /// criteria are shown. Any is ignored.
        /// </summary>
        public static IReadOnlyList<string> ActiveAntigens(IEnumerable<AntigenCriterionRow> criteria)
        {
            var antigens = new List<string>();
            foreach (var criterion in criteria)
            {
                if (criterion.Selected is "+" or "-")
                    antigens.Add(criterion.Antigen);
            }
            return antigens;
        }

        private void OpenSelected()
        {
            if (SelectedResult != null)
                OpenResult(SelectedResult);
        }

        private void RunSearch()
        {
            var criteria = Criteria
                .Where(c => c.Selected != "Any")
                .ToDictionary(c => c.Antigen, c => c.Selected);

            if (criteria.Count == 0)
            {
                _main.SetStatus(Strings.Search_Msg_PleaseSelectLeastOneAntigenCriterion);
                return;
            }

            var matches = _db.SearchCellsByProfile(criteria, SelectedZygosity);
            _completedStatus = FormatResultStatus(matches.Count, criteria.Count, SelectedZygosity);
            SelectedResult = null;
            Results.Clear();
            foreach (var (panel, cell) in matches)
                Results.Add(new SearchResultRow(panel, cell));

            PublishResultAntigen(LastActiveAntigen(Criteria), ActiveAntigens(Criteria));
            _main.SetStatus(ScreenStatus.Search(_completedStatus));
        }

        /// <summary>
        /// Status after a search. Homozygous and heterozygous are named so a
        /// smaller count is not read as an ordinary antigen-positive match.
        /// </summary>
        public static string FormatResultStatus(int cells, int criteria, string? zygosity)
        {
            var word = criteria == 1 ? "criterion" : "criteria";
            var line = Strings.Format(nameof(Strings.Search_Msg_FoundMatchingCells), cells, criteria, word);
            if (string.Equals(zygosity, AntigenConstants.ZygosityHomozygous, StringComparison.Ordinal))
                return line + Strings.Search_Msg_PositiveCellsHomozygous;
            if (string.Equals(zygosity, AntigenConstants.ZygosityHeterozygous, StringComparison.Ordinal))
                return line + Strings.Search_Msg_PositiveCellsHeterozygous;
            return line;
        }

        private void ClearCriteria()
        {
            foreach (var c in Criteria) c.Selected = "Any";
            SelectedZygosity = AntigenConstants.ZygosityBoth;
            _completedStatus = Strings.Search_Msg_SearchCriteriaCleared;
            SelectedResult = null;
            Results.Clear();
            PublishResultAntigen(null, null);
            _main.SetStatus(ScreenStatus.Search(_completedStatus));
        }

        private string? _resultAntigen;

        /// <summary>
        /// Last antigen the latest search filtered on. The results grid
        /// scrolls this column into view. Empty after Clear.
        /// </summary>
        public string? ResultAntigen => _resultAntigen;

        private IReadOnlyList<string> _resultAntigens = Array.Empty<string>();

        /// <summary>
        /// Antigens the latest search filtered on, in criteria order.
        /// When there are several, the results grid shows them first.
        /// Empty after Clear.
        /// </summary>
        public IReadOnlyList<string> ResultAntigens => _resultAntigens;

        /// <summary>
        /// Several search antigens lead the result row so the earlier one
        /// stays beside the later one. One antigen keeps the usual order.
        /// </summary>
        public static IReadOnlyList<string> ResultColumnOrder(
            IReadOnlyList<string> columns,
            IReadOnlyList<string>? searchAntigens) =>
            PanelsViewModel.PlaceSearchAntigensFirst(columns, searchAntigens);

        /// <summary>
        /// How many leading antigen columns stay on screen with the panel,
        /// lot, and cell when the row is scrolled. Two or more search
        /// antigens stay. One antigen, or a cleared search, leaves only
        /// the panel, lot, and cell frozen.
        /// </summary>
        public static int FrozenAntigenColumnCount(
            IReadOnlyList<string> columns,
            IReadOnlyList<string>? searchAntigens)
        {
            if (searchAntigens == null || searchAntigens.Count < 2)
                return 0;
            var order = ResultColumnOrder(columns, searchAntigens);
            var wanted = new HashSet<string>(searchAntigens, StringComparer.Ordinal);
            var count = 0;
            foreach (var column in order)
            {
                if (!wanted.Contains(column)) break;
                count++;
            }
            return count >= 2 ? count : 0;
        }

        /// <summary>
        /// Warehouse antigens with no typed value on any matching cell.
        /// NT is not a typing, so a column that is NT on every match is
        /// still left off. An empty result list hides nothing, so Clear
        /// keeps the usual columns. A typed +, ++, or minus keeps the column.
        /// </summary>
        public static IReadOnlyList<string> BlankWarehouseColumns(
            IReadOnlyList<string> warehouse,
            IEnumerable<SearchResultRow> rows)
        {
            var list = rows as ICollection<SearchResultRow> ?? rows.ToList();
            if (list.Count == 0)
                return Array.Empty<string>();

            var blank = new List<string>();
            foreach (var antigen in warehouse)
            {
                var typed = false;
                foreach (var row in list)
                {
                    if (row.Extra.TryGetValue(antigen, out var value) && IsTypedDisplay(value))
                    {
                        typed = true;
                        break;
                    }
                }
                if (!typed)
                    blank.Add(antigen);
            }
            return blank;
        }

        /// <summary>
        /// A result-grid mark that is a stored typing. Blank and NT are not.
        /// </summary>
        public static bool IsTypedDisplay(string? value) =>
            !string.IsNullOrWhiteSpace(value) &&
            !string.Equals(value, AntigenConstants.AntigenNotTested, StringComparison.Ordinal);

        private int _resultsRevision;

        /// <summary>
        /// Bumps after each search or clear so a repeat of the same antigen
        /// still scrolls the results grid.
        /// </summary>
        public int ResultsRevision => _resultsRevision;

        private void PublishResultAntigen(string? antigen, IReadOnlyList<string>? antigens)
        {
            _resultAntigen = antigen;
            _resultAntigens = antigens ?? Array.Empty<string>();
            OnPropertyChanged(nameof(ResultAntigen));
            OnPropertyChanged(nameof(ResultAntigens));
            _resultsRevision++;
            OnPropertyChanged(nameof(ResultsRevision));
        }

        /// <summary>
        /// Status for this screen. A finished search is repeated so leaving
        /// and returning does not show another screen's line. A selected
        /// row is named after that count.
        /// </summary>
        public void AnnounceStatus() =>
            _main.SetStatus(ScreenStatus.Search(_completedStatus, FormatSelectedResult(SelectedResult)));

        public static string? FormatSelectedResult(SearchResultRow? row)
        {
            if (row == null || string.IsNullOrEmpty(row.PanelName) || string.IsNullOrEmpty(row.CellNumber))
                return null;
            var lot = string.IsNullOrEmpty(row.LotNumber) ? "" : $" ({row.LotNumber})";
            return $"{row.PanelName}{lot} cell {row.CellNumber}";
        }

        private static string? ResultKey(SearchResultRow? row) =>
            row == null ? null : $"{row.PanelName}\u001f{row.LotNumber}\u001f{row.CellNumber}";
    }

    public class AntigenCriterionRow : BaseViewModel
    {
        public string Antigen { get; }
        public static string[] Options => new[] { "Any", "+", "-" };
        public ICommand CycleCommand { get; }

        private string _selected = "Any";
        public string Selected
        {
            get => _selected;
            set
            {
                if (SetField(ref _selected, value))
                    OnPropertyChanged(nameof(ChipLabel));
            }
        }

        public string ChipLabel => Selected == "Any" ? Antigen : $"{Antigen} {Selected}";

        public AntigenCriterionRow(string antigen)
        {
            Antigen = antigen;
            CycleCommand = new RelayCommand(Cycle);
        }

        public void Cycle()
        {
            Selected = Selected switch
            {
                "Any" => "+",
                "+" => "-",
                _ => "Any"
            };
        }
    }

    public class SearchResultRow
    {
        public int PanelId { get; }
        public string PanelName { get; }
        public string? LotNumber { get; }
        public string CellNumber { get; }

        // Antigen values
        public string D { get; }
        public string C { get; }
        public string c { get; }
        public string E { get; }
        public string e { get; }
        public string f { get; }
        public string Cw { get; }
        public string V { get; }
        public string K { get; }
        public string k { get; }
        public string Kpa { get; }
        public string Kpb { get; }
        public string Jsa { get; }
        public string Jsb { get; }
        public string Jka { get; }
        public string Jkb { get; }
        public string Fya { get; }
        public string Fyb { get; }
        public string Lea { get; }
        public string Leb { get; }
        public string M { get; }
        public string N { get; }
        public string S { get; }
        public string s { get; }
        public string Lua { get; }
        public string Lub { get; }
        public string Xga { get; }
        public string P1 { get; }
        public IReadOnlyDictionary<string, string> Extra { get; }

        public SearchResultRow(Panel panel, PanelCell cell)
        {
            PanelId = panel.PanelId;
            PanelName = panel.Name;
            LotNumber = panel.LotNumber;
            CellNumber = cell.CellNumber;
            D = DisplayTyping(cell, "D"); C = DisplayTyping(cell, "C"); c = DisplayTyping(cell, "c");
            E = DisplayTyping(cell, "E"); e = DisplayTyping(cell, "e"); f = DisplayTyping(cell, "f");
            Cw = DisplayTyping(cell, "Cw"); V = DisplayTyping(cell, "V");
            K = DisplayTyping(cell, "K"); k = DisplayTyping(cell, "k");
            Kpa = DisplayTyping(cell, "Kpa"); Kpb = DisplayTyping(cell, "Kpb");
            Jsa = DisplayTyping(cell, "Jsa"); Jsb = DisplayTyping(cell, "Jsb");
            Jka = DisplayTyping(cell, "Jka"); Jkb = DisplayTyping(cell, "Jkb");
            Fya = DisplayTyping(cell, "Fya"); Fyb = DisplayTyping(cell, "Fyb");
            Lea = DisplayTyping(cell, "Lea"); Leb = DisplayTyping(cell, "Leb");
            M = DisplayTyping(cell, "M"); N = DisplayTyping(cell, "N");
            S = DisplayTyping(cell, "S"); s = DisplayTyping(cell, "s");
            Lua = DisplayTyping(cell, "Lua"); Lub = DisplayTyping(cell, "Lub");
            Xga = DisplayTyping(cell, "Xga"); P1 = DisplayTyping(cell, "P1");
            Extra = AntigenConstants.WarehouseAntigens.ToDictionary(
                ag => ag, ag => DisplayTyping(cell, ag));
        }

        private static string DisplayTyping(PanelCell cell, string antigen) =>
            cell.GetTypedValue(antigen) ?? AntigenConstants.AntigenNotTested;
    }
}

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
    public class WorklistViewModel : BaseViewModel
    {
        private readonly DatabaseService _db;
        private readonly MainViewModel _main;
        private List<WorklistItem> _allItems = new();

        public ObservableCollection<WorklistItem> Items { get; } = new();

        private WorklistItem? _selectedItem;
        public WorklistItem? SelectedItem
        {
            get => _selectedItem;
            set => SetField(ref _selectedItem, value);
        }

        private int _incompleteCount;
        public int IncompleteCount
        {
            get => _incompleteCount;
            private set => SetField(ref _incompleteCount, value);
        }

        private int _staleCount;
        public int StaleCount
        {
            get => _staleCount;
            private set => SetField(ref _staleCount, value);
        }

        private int _expiringCount;
        public int ExpiringCount
        {
            get => _expiringCount;
            private set => SetField(ref _expiringCount, value);
        }

        private int _expiredCount;
        public int ExpiredCount
        {
            get => _expiredCount;
            private set => SetField(ref _expiredCount, value);
        }

        private int _reviewCount;
        /// <summary>Items in the Review category: every kind without its own card.</summary>
        public int ReviewCount
        {
            get => _reviewCount;
            private set => SetField(ref _reviewCount, value);
        }

        private int _titerCount;
        /// <summary>Open specimens with a titer at or above the lab's critical titer.</summary>
        public int TiterCount
        {
            get => _titerCount;
            private set => SetField(ref _titerCount, value);
        }

        public bool ShowTiter
        {
            get => AppSettings.Current.WorklistShowTiter;
            set
            {
                if (AppSettings.Current.WorklistShowTiter == value) return;
                AppSettings.Current.WorklistShowTiter = value;
                OnPropertyChanged();
                PersistFilters();
            }
        }

        public int TotalCount => _allItems.Count;

        /// <summary>Every item before category and Find filtering (the status-bar alert reads these).</summary>
        public IReadOnlyList<WorklistItem> AllItems => _allItems;

        public bool ShowReview
        {
            get => AppSettings.Current.WorklistShowReview;
            set
            {
                if (AppSettings.Current.WorklistShowReview == value) return;
                AppSettings.Current.WorklistShowReview = value;
                OnPropertyChanged();
                PersistFilters();
            }
        }

        public bool ShowIncomplete
        {
            get => AppSettings.Current.WorklistShowIncomplete;
            set
            {
                if (AppSettings.Current.WorklistShowIncomplete == value) return;
                AppSettings.Current.WorklistShowIncomplete = value;
                OnPropertyChanged();
                PersistFilters();
            }
        }

        public bool ShowStale
        {
            get => AppSettings.Current.WorklistShowStale;
            set
            {
                if (AppSettings.Current.WorklistShowStale == value) return;
                AppSettings.Current.WorklistShowStale = value;
                OnPropertyChanged();
                PersistFilters();
            }
        }

        public bool ShowExpiring
        {
            get => AppSettings.Current.WorklistShowExpiring;
            set
            {
                if (AppSettings.Current.WorklistShowExpiring == value) return;
                AppSettings.Current.WorklistShowExpiring = value;
                OnPropertyChanged();
                PersistFilters();
            }
        }

        public bool ShowExpired
        {
            get => AppSettings.Current.WorklistShowExpired;
            set
            {
                if (AppSettings.Current.WorklistShowExpired == value) return;
                AppSettings.Current.WorklistShowExpired = value;
                OnPropertyChanged();
                PersistFilters();
            }
        }

        private string _listFilter = string.Empty;
        public string ListFilter
        {
            get => _listFilter;
            set { if (SetField(ref _listFilter, value)) ApplyFilter(); }
        }

        public bool IncompleteIsolated => AppSettings.Current.IsWorklistCategoryIsolated("Incomplete");
        public bool StaleIsolated => AppSettings.Current.IsWorklistCategoryIsolated("Stale");
        public bool ExpiringIsolated => AppSettings.Current.IsWorklistCategoryIsolated("Expiring");
        public bool ExpiredIsolated => AppSettings.Current.IsWorklistCategoryIsolated("Expired");
        public bool ReviewIsolated => AppSettings.Current.IsWorklistCategoryIsolated("Review");
        public bool TiterIsolated => AppSettings.Current.IsWorklistCategoryIsolated("Titer");
        public string IsolatedKindLabel => AppSettings.Current.IsolatedWorklistLabel;
        public bool HasIsolatedKind => !string.IsNullOrEmpty(IsolatedKindLabel);

        public ICommand RefreshCommand { get; }
        public ICommand OpenCommand { get; }
        public ICommand ShowAllCommand { get; }
        public ICommand IsolateKindCommand { get; }
        public ICommand VerifyTypingCommand { get; }

        // ── Saved Worklist views (per login) ──────────────────────────
        public ObservableCollection<SavedWorklistView> SavedViews { get; } = new();
        public ICommand SaveViewCommand { get; }
        public ICommand DeleteViewCommand { get; }

        private SavedWorklistView? _selectedSavedView;
        /// <summary>Choosing a saved view shows its categories and Find text.</summary>
        public SavedWorklistView? SelectedSavedView
        {
            get => _selectedSavedView;
            set
            {
                if (!SetField(ref _selectedSavedView, value) || value == null) return;
                ApplyView(value);
            }
        }

        /// <summary>Shows exactly the view's categories and sets its Find text.</summary>
        public void ApplyView(SavedWorklistView view)
        {
            var s = AppSettings.Current;
            foreach (var c in LabSettings.WorklistCategories)
                s.SetWorklistCategory(c, System.Array.IndexOf(view.Categories, c) >= 0);
            _listFilter = view.Filter;
            OnPropertyChanged(nameof(ListFilter));
            NotifyFilterProperties();
            PersistFilters();
        }

        /// <summary>The current categories and Find text, as a view to save.</summary>
        public SavedWorklistView CurrentView(string name) =>
            new(name, LabSettings.WorklistCategories.Where(AppSettings.Current.ShowsWorklistCategory).ToArray(), ListFilter);

        public void LoadSavedViews()
        {
            var keep = _selectedSavedView?.Name;
            SavedViews.Clear();
            foreach (var v in Services.SavedViews.WorklistViews(_session.CurrentLogin)) SavedViews.Add(v);
            _selectedSavedView = SavedViews.FirstOrDefault(v => v.Name == keep);
            OnPropertyChanged(nameof(SelectedSavedView));
        }

        private void SaveView()
        {
            var name = Views.Dialogs.NamePromptDialog.Ask(Strings.Worklist_Msg_SaveWorklistView,
                Strings.Worklist_Msg_NameShownCategoriesFindTextSaved, _selectedSavedView?.Name ?? "");
            if (name == null) return;
            try
            {
                Services.SavedViews.SaveWorklistView(_session.CurrentLogin, CurrentView(name));
            }
            catch (System.Exception ex) when (ex is System.ArgumentException or System.IO.IOException or System.UnauthorizedAccessException)
            {
                System.Windows.MessageBox.Show(ex.Message, Strings.Worklist_Msg_SaveWorklistView,
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                return;
            }
            LoadSavedViews();
            _selectedSavedView = SavedViews.FirstOrDefault(v => string.Equals(v.Name, name.Trim(), System.StringComparison.OrdinalIgnoreCase));
            OnPropertyChanged(nameof(SelectedSavedView));
            _main.SetStatus(Strings.Format(nameof(Strings.Worklist_Msg_SavedWorklistView), name.Trim()));
        }

        private void DeleteView()
        {
            if (_selectedSavedView is not { } view) return;
            if (System.Windows.MessageBox.Show(Strings.Format(nameof(Strings.Worklist_Msg_DeleteSavedWorklistView), view.Name), Strings.Worklist_Msg_DeleteWorklistView,
                    System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes) return;
            Services.SavedViews.DeleteWorklistView(_session.CurrentLogin, view.Name);
            _selectedSavedView = null;
            LoadSavedViews();
            _main.SetStatus(Strings.Format(nameof(Strings.Worklist_Msg_DeletedWorklistView), view.Name));
        }

        /// <summary>Who is using the application; change commands are disabled while it may not record.</summary>
        private readonly ISessionContext _session;

        /// <param name="session">The session; the database's session when null.</param>
        public WorklistViewModel(DatabaseService db, MainViewModel main, ISessionContext? session = null)
        {
            _db = db;
            _session = session ?? db.Session;
            _main = main;
            RefreshCommand = new AsyncRelayCommand(RefreshAsync);
            OpenCommand = new RelayCommand(OpenSelected, () => SelectedItem != null);
            ShowAllCommand = new RelayCommand(ShowAllCategories);
            IsolateKindCommand = new RelayCommand(IsolateOrRestoreKind);
            VerifyTypingCommand = new RelayCommand(VerifySelectedTyping,
                () => SelectedItem is { Kind: WorklistKind.ExtraAntigenReview, PanelId: not null, Antigen: not null });
            SaveViewCommand = new RelayCommand(SaveView);
            DeleteViewCommand = new RelayCommand(DeleteView, () => _selectedSavedView != null);
            LoadSavedViews();
            Refresh();
        }

        /// <summary>Re-reads the Worklist now, on the calling thread.</summary>
        public void Refresh()
        {
            _refreshGeneration++;
            Apply(_db.GetWorklistItems(AppSettings.Current.ExpirationWarningDays));
        }

        // Counts refreshes, so a background query that finishes after a newer refresh is dropped.
        private int _refreshGeneration;

        /// <summary>
        /// Re-reads the Worklist with the query on a background thread (it reads every open
        /// specimen); the list updates on the UI thread when it finishes. A refresh started later
        /// wins over this one. Without a dispatcher (tests that build the window off-screen) it
        /// refreshes inline: a continuation on a pool thread must not change the bound list.
        /// </summary>
        public async Task RefreshAsync()
        {
            if (System.Threading.SynchronizationContext.Current is not System.Windows.Threading.DispatcherSynchronizationContext)
            {
                Refresh();
                return;
            }
            var generation = ++_refreshGeneration;
            var days = AppSettings.Current.ExpirationWarningDays;
            var items = await RunBusyAsync(Strings.Worklist_Msg_RefreshingWorklist, () => _db.GetWorklistItems(days), _main);
            if (generation == _refreshGeneration)
                Apply(items);
        }

        private void Apply(List<WorklistItem> items)
        {
            var title = SelectedItem?.Title;
            var kind = SelectedItem?.Kind;
            _allItems = items;
            IncompleteCount = _allItems.Count(i => i.Kind == WorklistKind.IncompleteReactions);
            StaleCount = _allItems.Count(i => i.Kind == WorklistKind.StaleAnalysis);
            ExpiringCount = _allItems.Count(i =>
                i.Kind is WorklistKind.ExpiringSpecimen or WorklistKind.ExpiringPanel);
            ExpiredCount = _allItems.Count(i =>
                i.Kind is WorklistKind.ExpiredSpecimen or WorklistKind.ExpiredPanel);
            ReviewCount = _allItems.Count(i => LabSettings.WorklistCategory(i.Kind) == "Review");
            TiterCount = _allItems.Count(i => i.Kind == WorklistKind.CriticalTiter);
            OnPropertyChanged(nameof(TotalCount));
            NotifyFilterProperties();
            ApplyFilter(title, kind);
            _main.UpdateAlerts(_allItems);
        }

        private void ApplyFilter(string? title = null, WorklistKind? kind = null)
        {
            title ??= SelectedItem?.Title;
            kind ??= SelectedItem?.Kind;
            var settings = AppSettings.Current;
            Items.Clear();
            foreach (var item in _allItems.Where(i =>
                         settings.ShowsWorklistKind(i.Kind) && i.MatchesFilter(_listFilter)))
                Items.Add(item);
            SelectedItem = Items.FirstOrDefault(i => i.Title == title && i.Kind == kind)
                ?? Items.FirstOrDefault();

            // A refresh while another screen is open must not replace that
            // screen's status. Opening Worklist announces on its own.
            if (_main.SelectedTabIndex == MainTabs.Worklist)
                AnnounceStatus();
        }

        private void VerifySelectedTyping()
        {
            if (SelectedItem is not { Kind: WorklistKind.ExtraAntigenReview, PanelId: int panelId, Antigen: string antigen }) return;
            if (System.Windows.MessageBox.Show(
                    Strings.Format(nameof(Strings.Worklist_Msg_ConfirmNegativeEveryCellPrintedVendor), antigen, SelectedItem.Title),
                    Strings.Worklist_Msg_MarkTypingVerified, System.Windows.MessageBoxButton.YesNo,
                    System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes) return;
            try
            {
                _db.VerifyExtraAntigenTyping(panelId, antigen);
            }
            catch (System.Exception ex) when (ex is System.UnauthorizedAccessException or System.ArgumentException)
            {
                System.Windows.MessageBox.Show(ex.Message, Strings.Worklist_Msg_MarkTypingVerified,
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                return;
            }
            _main.SetStatus(Strings.Format(nameof(Strings.Worklist_Msg_TypingMarkedVerified), antigen, SelectedItem.Title));
            Refresh();
        }

        public void AnnounceStatus() =>
            _main.SetStatus(ScreenStatus.Worklist(_allItems.Count, Items.Count));

        private void PersistFilters()
        {
            SettingsService.Save();
            ApplyFilter();
        }

        private void ShowAllCategories()
        {
            var s = AppSettings.Current;
            if (s.ShowsAllWorklistCategories)
            {
                ApplyFilter();
                return;
            }

            foreach (var c in LabSettings.WorklistCategories) s.SetWorklistCategory(c, true);
            NotifyFilterProperties();
            PersistFilters();
        }

        /// <summary>Shows only <paramref name="category"/> (from the Home tab); the choice is saved like the filter buttons.</summary>
        public void ShowOnlyCategory(string category)
        {
            if (System.Array.IndexOf(LabSettings.WorklistCategories, category) < 0) return;
            var s = AppSettings.Current;
            foreach (var c in LabSettings.WorklistCategories) s.SetWorklistCategory(c, c == category);
            NotifyFilterProperties();
            PersistFilters();
        }

        private void IsolateOrRestoreKind(object? parameter)
        {
            var key = parameter as string;
            if (string.IsNullOrEmpty(key)) return;
            AppSettings.Current.IsolateOrRestoreWorklistCategory(key);
            NotifyFilterProperties();
            PersistFilters();
        }

        private void NotifyFilterProperties()
        {
            OnPropertyChanged(nameof(ShowIncomplete));
            OnPropertyChanged(nameof(ShowStale));
            OnPropertyChanged(nameof(ShowExpiring));
            OnPropertyChanged(nameof(ShowExpired));
            OnPropertyChanged(nameof(ShowReview));
            OnPropertyChanged(nameof(ReviewIsolated));
            OnPropertyChanged(nameof(ShowTiter));
            OnPropertyChanged(nameof(TiterIsolated));
            OnPropertyChanged(nameof(IncompleteIsolated));
            OnPropertyChanged(nameof(StaleIsolated));
            OnPropertyChanged(nameof(ExpiringIsolated));
            OnPropertyChanged(nameof(ExpiredIsolated));
            OnPropertyChanged(nameof(IsolatedKindLabel));
            OnPropertyChanged(nameof(HasIsolatedKind));
        }

        public void OpenItem(WorklistItem item)
        {
            SelectedItem = item;
            _main.NavigateToWorklistItem(item);
        }

        private void OpenSelected()
        {
            if (SelectedItem == null) return;
            OpenItem(SelectedItem);
        }
    }
}

using HemoIQ.Resources;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    /// <summary>
    /// The Home tab (#34): a read-only summary. It refreshes in the background when the tab is
    /// selected and whenever the Worklist refreshes (after changes) while Home is showing.
    /// </summary>
    public class HomeViewModel : BaseViewModel
    {
        private readonly DatabaseService _db;
        private readonly MainViewModel _main;
        private readonly ISessionContext _session;

        public ObservableCollection<DashboardCategory> Categories { get; } = new();
        public ObservableCollection<DashboardPeriod> Periods { get; } = new();
        public ObservableCollection<DashboardAlert> Alerts { get; } = new();
        public ObservableCollection<DashboardSpecimen> RecentSpecimens { get; } = new();

        public ICommand OpenCategoryCommand { get; }
        public ICommand OpenSpecimenCommand { get; }
        public ICommand OpenAlertCommand { get; }
        public ICommand NewSpecimenCommand { get; }
        public ICommand ImportPanelCommand { get; }
        public ICommand SearchCommand { get; }
        public ICommand RefreshCommand { get; }

        private HomeDashboardSnapshot _snapshot = new();
        public HomeDashboardSnapshot Snapshot => _snapshot;

        public string Greeting => string.IsNullOrWhiteSpace(_snapshot.Login)
            ? "Home"
            : $"Home: {_snapshot.Login}";

        public string OpenSummary =>
            Strings.Format(nameof(Strings.Home_Msg_OpenInvestigationS), _snapshot.OpenInvestigations) +
            (_snapshot.ReviewRequired ? Strings.Format(nameof(Strings.Home_Msg_AwaitingSupervisorReview), _snapshot.AwaitingReviewTotal) : "");

        public string ReviewNote => _snapshot.ReviewRequired
            ? Strings.Home_Msg_AwaitingReviewConfirmedPeriodNoSupervisor
            : Strings.Home_Msg_SupervisorReviewNotRequiredPreferencesSo;

        public bool HasRecentSpecimens => RecentSpecimens.Count > 0;

        private DashboardSpecimen? _selectedSpecimen;
        public DashboardSpecimen? SelectedSpecimen
        {
            get => _selectedSpecimen;
            set => SetField(ref _selectedSpecimen, value);
        }

        private string _updatedText = "";
        public string UpdatedText
        {
            get => _updatedText;
            private set => SetField(ref _updatedText, value);
        }

        public HomeViewModel(DatabaseService db, MainViewModel main, ISessionContext? session = null)
        {
            _db = db;
            _main = main;
            _session = session ?? db.Session;
            OpenCategoryCommand = new RelayCommand(p => { if (p is string c) _main.OpenWorklistCategory(c); });
            OpenSpecimenCommand = new RelayCommand(p =>
            {
                var accession = (p as DashboardSpecimen ?? SelectedSpecimen)?.Accession;
                if (accession != null) _main.OpenSpecimen(accession);
            });
            OpenAlertCommand = new RelayCommand(p =>
            {
                if (p is DashboardAlert { Category: string c }) _main.OpenWorklistCategory(c);
            });
            NewSpecimenCommand = new RelayCommand(_main.StartNewSpecimen, () => _session.CanRecord);
            ImportPanelCommand = new RelayCommand(_main.StartPanelImport, () => _session.CanRecord);
            SearchCommand = new RelayCommand(() => _main.SelectedTabIndex = MainTabs.Search);
            RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => IsNotBusy);
        }

        /// <summary>Reads the dashboard now, on the calling thread (tests and Refresh All).</summary>
        public void Refresh() => Apply(Compute(_main.WorklistVM.AllItems.ToList()));

        private int _generation;

        /// <summary>Reads the dashboard on a background thread; the newest refresh wins.</summary>
        public async Task RefreshAsync()
        {
            var generation = ++_generation;
            var items = _main.WorklistVM.AllItems.ToList();
            var snapshot = await RunBusyAsync(Strings.Home_Msg_RefreshingHome, () => Compute(items), _main);
            if (generation == _generation) Apply(snapshot);
        }

        private HomeDashboardSnapshot Compute(IReadOnlyList<WorklistItem> items) =>
            HomeDashboard.Compute(_db, items, AppSettings.Current, DateTime.Now, _session.CurrentLogin);

        private void Apply(HomeDashboardSnapshot snapshot)
        {
            _snapshot = snapshot;
            Reset(Categories, snapshot.Categories);
            Reset(Periods, new[] { snapshot.Today, snapshot.Week });
            Reset(Alerts, snapshot.Alerts);
            var selected = SelectedSpecimen?.Accession;
            Reset(RecentSpecimens, snapshot.RecentSpecimens);
            SelectedSpecimen = RecentSpecimens.FirstOrDefault(s => s.Accession == selected);
            UpdatedText = Strings.Format(nameof(Strings.Home_Msg_Updated), DateTime.Now);
            OnPropertyChanged(nameof(Snapshot));
            OnPropertyChanged(nameof(Greeting));
            OnPropertyChanged(nameof(OpenSummary));
            OnPropertyChanged(nameof(ReviewNote));
            OnPropertyChanged(nameof(HasRecentSpecimens));
            if (_main.SelectedTabIndex == MainTabs.Home) AnnounceStatus();
        }

        private static void Reset<T>(ObservableCollection<T> target, IEnumerable<T> items)
        {
            target.Clear();
            foreach (var item in items) target.Add(item);
        }

        public void AnnounceStatus()
        {
            var waiting = _snapshot.Categories.Sum(c => c.Count);
            _main.SetStatus(Strings.Format(nameof(Strings.Home_Msg_HomeWorklistItemS), waiting, OpenSummary));
        }
    }
}

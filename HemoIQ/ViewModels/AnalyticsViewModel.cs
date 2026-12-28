using HemoIQ.Resources;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    public class AnalyticsViewModel : BaseViewModel
    {
        private readonly DatabaseService _db;
        private readonly MainViewModel? _main;

        public ObservableCollection<AntibodyCountRow> Rows { get; } = new();
        public ObservableCollection<AntibodyTrendPoint> Trend { get; } = new();

        // ── Monthly antibody prevalence (#47) ──

        /// <summary>A selectable antibody for the prevalence chart.</summary>
        public sealed class PrevalenceChoice : BaseViewModel
        {
            private readonly Action _changed;
            public PrevalenceChoice(string antibody, int total, bool selected, Action changed)
            {
                Antibody = antibody;
                Total = total;
                _isSelected = selected;
                _changed = changed;
            }

            public string Antibody { get; }
            /// <summary>Patient-months in the range.</summary>
            public int Total { get; }
            public string Display => $"{Antibody} ({Total})";

            private bool _isSelected;
            public bool IsSelected
            {
                get => _isSelected;
                set { if (SetField(ref _isSelected, value)) _changed(); }
            }
        }

        /// <summary>Antibodies shown on the prevalence chart by default: the most frequent.</summary>
        public const int DefaultPrevalenceSeries = 5;

        private AntibodyPrevalenceResult _prevalence = AntibodyPrevalenceResult.Empty;
        public AntibodyPrevalenceResult Prevalence => _prevalence;
        public ObservableCollection<PrevalenceChoice> PrevalenceChoices { get; } = new();
        /// <summary>The table: one row per month and selected antibody.</summary>
        public ObservableCollection<PrevalencePoint> PrevalenceRows { get; } = new();
        public ICommand ExportPrevalenceCommand { get; }
        public ICommand SelectTopPrevalenceCommand { get; }
        public string PrevalenceRule => AntibodyPrevalenceService.CountingRule;

        private bool _prevalenceShowPercent;
        /// <summary>Chart percentages of patients investigated instead of patient counts.</summary>
        public bool PrevalenceShowPercent
        {
            get => _prevalenceShowPercent;
            set
            {
                if (!SetField(ref _prevalenceShowPercent, value)) return;
                OnPropertyChanged(nameof(PrevalenceShowCounts));
                PrevalenceChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>The inverse of <see cref="PrevalenceShowPercent"/>, for the Patients option.</summary>
        public bool PrevalenceShowCounts
        {
            get => !_prevalenceShowPercent;
            set => PrevalenceShowPercent = !value;
        }

        /// <summary>The prevalence selection or data changed; the view redraws its chart.</summary>
        public event EventHandler? PrevalenceChanged;

        public IReadOnlyList<string> SelectedPrevalenceAntibodies =>
            PrevalenceChoices.Where(c => c.IsSelected).Select(c => c.Antibody).ToList();

        private bool _applyingPrevalence;

        private void ApplyPrevalence(AntibodyPrevalenceResult result)
        {
            var previous = PrevalenceChoices.Where(c => c.IsSelected).Select(c => c.Antibody).ToHashSet(StringComparer.Ordinal);
            var keepPrevious = previous.Count > 0 && result.Series.Any(s => previous.Contains(s.Antibody));
            var top = result.TopAntibodies(DefaultPrevalenceSeries).ToHashSet(StringComparer.Ordinal);
            _prevalence = result;
            _applyingPrevalence = true;
            PrevalenceChoices.Clear();
            foreach (var series in result.Series)
                PrevalenceChoices.Add(new PrevalenceChoice(series.Antibody, series.Total,
                    keepPrevious ? previous.Contains(series.Antibody) : top.Contains(series.Antibody), OnPrevalenceSelectionChanged));
            _applyingPrevalence = false;
            OnPropertyChanged(nameof(Prevalence));
            OnPrevalenceSelectionChanged();
        }

        private void OnPrevalenceSelectionChanged()
        {
            if (_applyingPrevalence) return;
            var selected = SelectedPrevalenceAntibodies.ToHashSet(StringComparer.Ordinal);
            PrevalenceRows.Clear();
            foreach (var p in _prevalence.Points.Where(p => selected.Contains(p.Antibody)))
                PrevalenceRows.Add(p);
            PrevalenceChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Selects the most frequent antibodies only.</summary>
        public void SelectTopPrevalence()
        {
            var top = _prevalence.TopAntibodies(DefaultPrevalenceSeries).ToHashSet(StringComparer.Ordinal);
            _applyingPrevalence = true;
            foreach (var c in PrevalenceChoices) c.IsSelected = top.Contains(c.Antibody);
            _applyingPrevalence = false;
            OnPrevalenceSelectionChanged();
        }

        /// <summary>Writes the selected series, the long-form table and the per-patient counts to an .xlsx file.</summary>
        public void ExportPrevalence(string path)
        {
            var selected = SelectedPrevalenceAntibodies;
            XlsxWriter.Write(path, AntibodyPrevalenceService.ToWorksheets(_prevalence, FromDate, ToDate,
                selected.Count == 0 ? null : selected, DateTime.Now));
        }

        private void ExportPrevalenceInteractive()
        {
            var dlg = new SaveFileDialog
            {
                Filter = "Excel workbook (*.xlsx)|*.xlsx",
                DefaultExt = "xlsx",
                FileName = $"hemoiq-antibody-prevalence-{DateTime.Now:yyyyMMdd}.xlsx",
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                ExportPrevalence(dlg.FileName);
                _main?.SetStatus(Strings.Format(nameof(Strings.Analytics_Msg_AntibodyPrevalenceExported), dlg.FileName));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Analytics_Msg_ExportFailed), ex.Message), Strings.Analytics_Msg_Error, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public ICommand Last30DaysCommand { get; }
        public ICommand Last90DaysCommand { get; }
        public ICommand Last12MonthsCommand { get; }
        public ICommand AllTimeCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand ExportCsvCommand { get; }
        public ICommand OpenOverdueCommand { get; }
        public ICommand ShowOverridesCommand { get; }

        private List<AnalyticsCase> _overrideCases = new();
        /// <summary>Confirm ID and specimen-save warnings continued past in the range.</summary>
        public int OverrideCount => _overrideCases.Count;

        public ObservableCollection<OverdueInvestigation> Overdue { get; } = new();
        public ObservableCollection<TechnologistWorkload> Workload { get; } = new();
        public ObservableCollection<LocationWorkload> LocationWorkload { get; } = new();
        public ObservableCollection<UserActivity> UserActivity { get; } = new();

        /// <summary>Investigations behind the selected antibody, technologist, or location row.</summary>
        public ObservableCollection<AnalyticsCase> DrillCases { get; } = new();
        public ICommand OpenDrillCaseCommand { get; }

        private string _drillTitle = Strings.Analytics_Msg_SelectRowSeeItsInvestigations;
        public string DrillTitle
        {
            get => _drillTitle;
            private set => SetField(ref _drillTitle, value);
        }

        private AnalyticsCase? _selectedDrillCase;
        public AnalyticsCase? SelectedDrillCase
        {
            get => _selectedDrillCase;
            set => SetField(ref _selectedDrillCase, value);
        }

        private AntibodyCountRow? _selectedAntibody;
        public AntibodyCountRow? SelectedAntibody
        {
            get => _selectedAntibody;
            set
            {
                if (!SetField(ref _selectedAntibody, value) || value == null) return;
                ShowDrill(Strings.Format(nameof(Strings.Analytics_Msg_ConfirmedInvestigations), value.Antibody, RangeLabel),
                    AntibodyAnalyticsService.CasesForAntibody(_db.GetAllSpecimens(), FromDate, ToDate, value.Antibody));
            }
        }

        private TechnologistWorkload? _selectedWorkload;
        public TechnologistWorkload? SelectedWorkload
        {
            get => _selectedWorkload;
            set
            {
                if (!SetField(ref _selectedWorkload, value) || value == null) return;
                ShowDrill(Strings.Format(nameof(Strings.Analytics_Msg_ConfirmationsReviews), value.Display, RangeLabel),
                    WorkloadService.CasesForTechnologist(_db.GetAllSpecimens(), FromDate, ToDate, value.Initials));
            }
        }

        private UserActivity? _selectedActivity;
        /// <summary>Selecting a login lists the cases where it continued past a warning.</summary>
        public UserActivity? SelectedActivity
        {
            get => _selectedActivity;
            set
            {
                if (!SetField(ref _selectedActivity, value) || value == null) return;
                ShowDrill(Strings.Format(nameof(Strings.Analytics_Msg_WarningsOverridden), value.Display, RangeLabel),
                    OverrideAnalytics.Cases(_db, FromDate, ToDate, value.Login));
            }
        }

        private LocationWorkload? _selectedLocation;
        public LocationWorkload? SelectedLocation
        {
            get => _selectedLocation;
            set
            {
                if (!SetField(ref _selectedLocation, value) || value == null) return;
                ShowDrill(Strings.Format(nameof(Strings.Analytics_Msg_InvestigationsReceived), value.Location, RangeLabel),
                    WorkloadService.CasesForLocation(_db.GetAllSpecimens(), FromDate, ToDate, value.Location));
            }
        }

        private void ShowDrill(string title, IEnumerable<AnalyticsCase> cases)
        {
            DrillCases.Clear();
            foreach (var c in cases) DrillCases.Add(c);
            DrillTitle = $"{title} — {DrillCases.Count}";
            SelectedDrillCase = DrillCases.FirstOrDefault();
        }

        private void OpenDrillCase()
        {
            if (SelectedDrillCase == null || _main == null) return;
            _main.NavigateToWorklistItem(new WorklistItem { AccessionNumber = SelectedDrillCase.Accession, TargetTab = "Specimens" });
        }

        private OverdueInvestigation? _selectedOverdue;
        public OverdueInvestigation? SelectedOverdue
        {
            get => _selectedOverdue;
            set => SetField(ref _selectedOverdue, value);
        }

        private TurnaroundResult _turnaround = new();
        public TurnaroundResult Turnaround
        {
            get => _turnaround;
            private set
            {
                if (!SetField(ref _turnaround, value)) return;
                OnPropertyChanged(nameof(ConfirmMedian));
                OnPropertyChanged(nameof(ConfirmP90));
                OnPropertyChanged(nameof(ReviewMedian));
                OnPropertyChanged(nameof(OverdueLabel));
            }
        }

        public string ConfirmMedian => Turnaround.ReceivedToConfirmed.MedianDisplay("d");
        public string ConfirmP90 =>
            Strings.Format(nameof(Strings.Analytics_Msg_N90thPctN), Turnaround.ReceivedToConfirmed.P90Display("d"), Turnaround.ReceivedToConfirmed.Count);
        public string ReviewMedian =>
            $"{Turnaround.ConfirmedToReviewed.MedianDisplay("h")} (n={Turnaround.ConfirmedToReviewed.Count})";
        public string OverdueLabel => $"{Turnaround.Overdue.Count} open > {Turnaround.ThresholdDays} d";

        public event EventHandler? ChartDataChanged;

        private DateTime? _fromDate;
        public DateTime? FromDate
        {
            get => _fromDate;
            set { if (SetField(ref _fromDate, value)) Recompute(); }
        }

        private DateTime? _toDate;
        public DateTime? ToDate
        {
            get => _toDate;
            set { if (SetField(ref _toDate, value)) Recompute(); }
        }

        private int _confirmedSpecimens;
        public int ConfirmedSpecimens
        {
            get => _confirmedSpecimens;
            private set => SetField(ref _confirmedSpecimens, value);
        }

        private int _distinctSpecificities;
        public int DistinctSpecificities
        {
            get => _distinctSpecificities;
            private set => SetField(ref _distinctSpecificities, value);
        }

        private int _totalOccurrences;
        public int TotalOccurrences
        {
            get => _totalOccurrences;
            private set => SetField(ref _totalOccurrences, value);
        }

        private string _mostCommonId = "—";
        public string MostCommonId
        {
            get => _mostCommonId;
            private set => SetField(ref _mostCommonId, value);
        }

        public bool IsAllTime => FromDate == null && ToDate == null;

        public string RangeLabel =>
            IsAllTime
                ? Strings.Analytics_Msg_AllTime
                : $"{FromDate?.ToString("yyyy-MM-dd") ?? "…"} to {ToDate?.ToString("yyyy-MM-dd") ?? "…"}";

        public AnalyticsViewModel(DatabaseService db, MainViewModel? main = null)
        {
            _db = db;
            _main = main;
            Last30DaysCommand = new AsyncRelayCommand(() => ApplyRangeAsync(DateTime.Today.AddDays(-30), DateTime.Today), () => IsNotBusy);
            Last90DaysCommand = new AsyncRelayCommand(() => ApplyRangeAsync(DateTime.Today.AddDays(-90), DateTime.Today), () => IsNotBusy);
            Last12MonthsCommand = new AsyncRelayCommand(() => ApplyRangeAsync(DateTime.Today.AddYears(-1), DateTime.Today), () => IsNotBusy);
            AllTimeCommand = new AsyncRelayCommand(() => ApplyRangeAsync(null, null), () => IsNotBusy);
            RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => IsNotBusy);
            ExportCsvCommand = new RelayCommand(ExportCsv);
            OpenOverdueCommand = new RelayCommand(OpenOverdue, () => SelectedOverdue != null);
            ShowOverridesCommand = new RelayCommand(() =>
                ShowDrill(Strings.Format(nameof(Strings.Analytics_Msg_WarningsOverridden2), RangeLabel), _overrideCases));
            OpenDrillCaseCommand = new RelayCommand(OpenDrillCase, () => SelectedDrillCase != null);
            ExportPrevalenceCommand = new RelayCommand(ExportPrevalenceInteractive, () => _prevalence.Months.Count > 0);
            SelectTopPrevalenceCommand = new RelayCommand(SelectTopPrevalence);
            _fromDate = DateTime.Today.AddYears(-1);
            _toDate = DateTime.Today;
            Recompute();
        }

        public void Refresh() => Recompute();

        /// <summary>
        /// <see cref="Refresh"/> with the queries and statistics on a background thread (they read
        /// every specimen and the audit log); the tables and charts update on the UI thread.
        /// </summary>
        public async Task RefreshAsync()
        {
            var from = FromDate;
            var to = ToDate;
            var threshold = AppSettings.Current.TurnaroundThresholdDays;
            var snapshot = await RunBusyAsync(Strings.Analytics_Msg_ComputingAnalytics,
                () => AnalyticsSnapshot.Compute(_db, from, to, threshold, DateTime.Now), _main);
            if (from == FromDate && to == ToDate)
                Apply(snapshot);
        }

        private async Task ApplyRangeAsync(DateTime? from, DateTime? to)
        {
            _fromDate = from;
            _toDate = to;
            OnPropertyChanged(nameof(FromDate));
            OnPropertyChanged(nameof(ToDate));
            await RefreshAsync();
        }

        /// <summary>Everything one refresh computes; built off the UI thread, applied on it.</summary>
        private sealed record AnalyticsSnapshot(
            AntibodyAnalyticsResult Antibodies,
            TurnaroundResult Turnaround,
            List<TechnologistWorkload> Workload,
            List<LocationWorkload> Locations,
            List<UserActivity> Activity,
            List<AnalyticsCase> Overrides,
            AntibodyPrevalenceResult Prevalence)
        {
            public static AnalyticsSnapshot Compute(DatabaseService db, DateTime? from, DateTime? to,
                int thresholdDays, DateTime now)
            {
                var antibodies = AntibodyAnalyticsService.Compute(db.GetAllSpecimens(), from, to);
                var specimens = db.GetAllSpecimens();
                var turnaround = TurnaroundService.Compute(specimens, from, to, thresholdDays, now,
                    s => InvestigationStatusService.Compute(db, s).Label);
                return new AnalyticsSnapshot(antibodies, turnaround,
                    WorkloadService.Compute(specimens, from, to, db.GetUsers()),
                    WorkloadService.ComputeByLocation(specimens, from, to),
                    UserActivityService.Compute(db, from, to),
                    OverrideAnalytics.Cases(db, from, to),
                    AntibodyPrevalenceService.Compute(specimens, from, to));
            }
        }

        public void AnnounceStatus() =>
            _main?.SetStatus(ScreenStatus.Analytics(RangeLabel, ConfirmedSpecimens));

        private void Recompute() => Apply(AnalyticsSnapshot.Compute(_db, FromDate, ToDate,
            AppSettings.Current.TurnaroundThresholdDays, DateTime.Now));

        private void Apply(AnalyticsSnapshot snapshot)
        {
            var result = snapshot.Antibodies;

            ConfirmedSpecimens = result.ConfirmedSpecimens;
            DistinctSpecificities = result.DistinctSpecificities;
            TotalOccurrences = result.TotalOccurrences;
            MostCommonId = result.MostCommonId;

            Rows.Clear();
            foreach (var row in result.Rows)
                Rows.Add(row);

            Trend.Clear();
            foreach (var point in result.Trend)
                Trend.Add(point);

            Turnaround = snapshot.Turnaround;
            Overdue.Clear();
            foreach (var o in Turnaround.Overdue) Overdue.Add(o);

            Workload.Clear();
            foreach (var w in snapshot.Workload) Workload.Add(w);
            LocationWorkload.Clear();
            foreach (var w in snapshot.Locations) LocationWorkload.Add(w);
            UserActivity.Clear();
            foreach (var a in snapshot.Activity) UserActivity.Add(a);
            _overrideCases = snapshot.Overrides;
            ApplyPrevalence(snapshot.Prevalence);
            OnPropertyChanged(nameof(OverrideCount));

            OnPropertyChanged(nameof(IsAllTime));
            OnPropertyChanged(nameof(RangeLabel));
            // The range or data changed, so the old drill-down list no longer matches the counts.
            _selectedAntibody = null; _selectedWorkload = null; _selectedLocation = null; _selectedActivity = null;
            OnPropertyChanged(nameof(SelectedActivity));
            OnPropertyChanged(nameof(SelectedAntibody));
            OnPropertyChanged(nameof(SelectedWorkload));
            OnPropertyChanged(nameof(SelectedLocation));
            DrillCases.Clear();
            DrillTitle = Strings.Analytics_Msg_SelectRowSeeItsInvestigations;
            ChartDataChanged?.Invoke(this, EventArgs.Empty);
            if (_main?.SelectedTabIndex == MainTabs.Analytics)
                AnnounceStatus();
        }

        public static IEnumerable<string> TurnaroundCsvLines(TurnaroundResult t)
        {
            static string N(double? v) => v is double d ? d.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) : "";
            yield return "";
            yield return "Turnaround,Count,Median,90th percentile,Unit";
            yield return $"Received to confirmed,{t.ReceivedToConfirmed.Count},{N(t.ReceivedToConfirmed.Median)},{N(t.ReceivedToConfirmed.Percentile90)},days";
            yield return $"Confirmed to supervisor review,{t.ConfirmedToReviewed.Count},{N(t.ConfirmedToReviewed.Median)},{N(t.ConfirmedToReviewed.Percentile90)},hours";
            yield return "";
            yield return $"Open investigations older than {t.ThresholdDays} days";
            yield return "Accession,Received,Age (days),Status";
            foreach (var o in t.Overdue)
                yield return $"{o.Accession},{o.Received},{o.AgeDays},{o.Status}";
        }

        public static IEnumerable<string> WorkloadCsvLines(IEnumerable<TechnologistWorkload> rows)
        {
            static string Q(string v) => v.Contains(',') || v.Contains('"') ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
            yield return "";
            yield return "Workload by technologist (confirmations by confirmed date, reviews by review date)";
            yield return "Initials,Name,Confirmed,Multiple antibodies,Supervisor reviews,Median received to confirmed (days)";
            foreach (var w in rows)
                yield return $"{Q(w.Initials)},{Q(w.Name)},{w.Confirmed},{w.MultipleAntibodies},{w.Reviewed}," +
                             (w.MedianConfirmDays is double d ? d.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) : "");
        }

        public static IEnumerable<string> LocationCsvLines(IEnumerable<LocationWorkload> rows)
        {
            static string Q(string v) => v.Contains(',') || v.Contains('"') ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
            yield return "";
            yield return "Workload by ordering location (investigations received in the range)";
            yield return "Ordering location,Received,Confirmed,Open,Median received to confirmed (days)";
            foreach (var w in rows)
                yield return $"{Q(w.Location)},{w.Received},{w.Confirmed},{w.Open}," +
                             (w.MedianConfirmDays is double d ? d.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) : "");
        }

        public static IEnumerable<string> UserActivityCsvLines(IEnumerable<UserActivity> rows)
        {
            static string Q(string v) => v.Contains(',') || v.Contains('"') ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
            yield return "";
            yield return "Activity by user (from the audit log, by local date of the event)";
            yield return "Login,Name,Reaction cells entered,Recorded results changed,Specimens,Identifications confirmed,Identifications cleared,Supervisor reviews,Warnings overridden";
            foreach (var a in rows)
                yield return $"{Q(a.Login)},{Q(a.Name)},{a.ReactionEntries},{a.ReactionChanges},{a.Specimens},{a.Confirmations},{a.Clears},{a.Reviews},{a.Overrides}";
        }

        public static IEnumerable<string> OverrideCsvLines(IEnumerable<AnalyticsCase> cases)
        {
            static string Q(string v) => "\"" + v.Replace("\"", "\"\"") + "\"";
            yield return "";
            yield return "Warnings overridden";
            yield return "Accession,Date,Final ID,Detail";
            foreach (var c in cases)
                yield return $"{Q(c.Accession)},{Q(c.Date)},{Q(c.FinalAntibodies)},{Q(c.Detail)}";
        }

        private void OpenOverdue()
        {
            if (SelectedOverdue == null || _main == null) return;
            _main.NavigateToWorklistItem(new WorklistItem
            {
                AccessionNumber = SelectedOverdue.Accession,
                TargetTab = "Specimens",
            });
        }

        private void ExportCsv()
        {
            var dlg = new SaveFileDialog { Filter = "CSV Files|*.csv", DefaultExt = "csv" };
            if (dlg.ShowDialog() != true) return;
            try
            {
                var result = new AntibodyAnalyticsResult
                {
                    ConfirmedSpecimens = ConfirmedSpecimens,
                    DistinctSpecificities = DistinctSpecificities,
                    TotalOccurrences = TotalOccurrences,
                    MostCommonId = MostCommonId,
                    Rows = Rows.ToList(),
                    Trend = Trend.ToList()
                };
                AntibodyAnalyticsService.ExportToCsv(result, FromDate, ToDate, dlg.FileName);
                File.AppendAllLines(dlg.FileName, TurnaroundCsvLines(Turnaround));
                File.AppendAllLines(dlg.FileName, WorkloadCsvLines(Workload));
                File.AppendAllLines(dlg.FileName, LocationCsvLines(LocationWorkload));
                File.AppendAllLines(dlg.FileName, UserActivityCsvLines(UserActivity));
                File.AppendAllLines(dlg.FileName, OverrideCsvLines(_overrideCases));
                _main?.SetStatus(Strings.Format(nameof(Strings.Analytics_Msg_CSVExported), dlg.FileName));
                MessageBox.Show(Strings.Analytics_Msg_CSVExportedSuccessfully, Strings.Analytics_Msg_Export,
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Analytics_Msg_ExportFailed), ex.Message), Strings.Analytics_Msg_Error,
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}

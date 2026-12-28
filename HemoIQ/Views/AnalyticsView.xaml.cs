using HemoIQ.Resources;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using HemoIQ.ViewModels;
using ScottPlot;
using ScottPlot.TickGenerators;

namespace HemoIQ.Views
{
    public partial class AnalyticsView : UserControl
    {
        private AnalyticsViewModel? _vm;

        /// <summary>Follows the theme's chart background so the charts re-render on a theme switch (#31).</summary>
        private static readonly DependencyProperty ChartThemeProperty =
            Themes.ChartTheme.RegisterTrackTheme<AnalyticsView>((d, _) => ((AnalyticsView)d).RefreshPlots());

        public AnalyticsView()
        {
            InitializeComponent();
            SetResourceReference(ChartThemeProperty, Themes.ChartTheme.TrackThemeProperty);
            DataContextChanged += OnDataContextChanged;
            Loaded += (_, _) => RefreshPlots();
            Unloaded += (_, _) => UnhookVm();
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            UnhookVm();
            _vm = DataContext as AnalyticsViewModel;
            if (_vm != null)
            {
                _vm.ChartDataChanged += OnChartDataChanged;
                _vm.PrevalenceChanged += OnPrevalenceChanged;
            }
            RefreshPlots();
        }

        private void UnhookVm()
        {
            if (_vm == null) return;
            _vm.ChartDataChanged -= OnChartDataChanged;
            _vm.PrevalenceChanged -= OnPrevalenceChanged;
            _vm = null;
        }

        private void OnChartDataChanged(object? sender, EventArgs e) => RefreshPlots();

        private void OnPrevalenceChanged(object? sender, EventArgs e) => RenderPrevalenceChart();

        private void DrillCases_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (DataContext is ViewModels.AnalyticsViewModel vm && vm.OpenDrillCaseCommand.CanExecute(null))
                vm.OpenDrillCaseCommand.Execute(null);
        }

        private void RefreshPlots()
        {
            if (BarPlot == null || TrendPlot == null) return;
            RenderBarChart();
            RenderTrendChart();
            RenderPrevalenceChart();
        }

        /// <summary>Distinguishable line colors for the selected antibodies (repeats after ten); the theme's ChartSeries0–9.</summary>
        private static readonly string[] SeriesColors =
            ["#1565C0", "#C62828", "#2E7D32", "#EF6C00", "#6A1B9A", "#00838F", "#AD1457", "#5D4037", "#455A64", "#9E9D24"];

        private void RenderPrevalenceChart()
        {
            if (PrevalencePlot == null) return;
            var plot = PrevalencePlot.Plot;
            plot.Clear();
            Themes.ChartTheme.Apply(plot, this);
            var percent = _vm?.PrevalenceShowPercent == true;
            plot.Title(percent ? Strings.Analytics_Msg_AntibodyPrevalencePatientsInvestigated : Strings.Analytics_Msg_PatientsEachAntibodyMonth);
            plot.Axes.Left.Label.Text = percent ? Strings.Analytics_Msg_Patients : Strings.Analytics_Patients;

            var result = _vm?.Prevalence;
            var selected = _vm?.SelectedPrevalenceAntibodies ?? Array.Empty<string>();
            if (result == null || result.Months.Count == 0 || selected.Count == 0)
            {
                ShowEmptyChart(plot, result == null || result.Months.Count == 0
                    ? Strings.Analytics_Msg_NoConfirmedIdentificationsRange
                    : Strings.Analytics_Msg_CheckOneMoreAntibodies);
                PrevalencePlot.Refresh();
                return;
            }

            var xs = Enumerable.Range(0, result.Months.Count).Select(i => (double)i).ToArray();
            var colorIndex = 0;
            foreach (var antibody in selected)
            {
                if (result.SeriesFor(antibody) is not { } series) continue;
                var ys = percent ? series.Percents.ToArray() : series.Counts.Select(c => (double)c).ToArray();
                var line = plot.Add.Scatter(xs, ys);
                line.LegendText = antibody;
                line.Color = Themes.ChartTheme.Series(this, colorIndex, SeriesColors[colorIndex % SeriesColors.Length]);
                colorIndex++;
                line.LineWidth = 2;
                line.MarkerSize = 5;
            }
            plot.ShowLegend(Alignment.UpperLeft);
            var ticks = result.Months.Select((m, i) => new Tick(i, m.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture))).ToArray();
            plot.Axes.Bottom.TickGenerator = new NumericManual(ticks);
            plot.Axes.Bottom.TickLabelStyle.Rotation = 45;
            plot.Axes.Bottom.TickLabelStyle.Alignment = Alignment.UpperRight;
            plot.Axes.AutoScale();
            plot.Axes.Left.Min = 0;
            plot.Axes.Margins(left: 0.05, right: 0.05, bottom: 0.2, top: 0.1);
            PrevalencePlot.Refresh();
        }

        private void RenderBarChart()
        {
            var plot = BarPlot.Plot;
            plot.Clear();
            plot.Title(Strings.Analytics_Msg_CountAntibody);
            plot.Axes.Bottom.Label.Text = Strings.Analytics_Count;
            Themes.ChartTheme.Apply(plot, this);

            var rows = _vm?.Rows.ToList() ?? new();
            if (rows.Count == 0)
            {
                ShowEmptyChart(plot, Strings.Analytics_Msg_NoConfirmedIdentificationsRange);
                BarPlot.Refresh();
                return;
            }

            var bars = rows.Select((row, i) => new Bar
            {
                Position = rows.Count - 1 - i,
                Value = row.Count,
                FillColor = Themes.ChartTheme.Series(this, 0, "#1565C0")
            }).ToList();
            var barPlot = plot.Add.Bars(bars);
            barPlot.Horizontal = true;

            var ticks = rows
                .Select((row, i) => new Tick(rows.Count - 1 - i, row.Antibody))
                .ToArray();
            plot.Axes.Left.TickGenerator = new NumericManual(ticks);
            plot.Axes.Bottom.Min = 0;
            plot.Axes.Margins(left: 0.02, right: 0.12, bottom: 0.05, top: 0.05);
            BarPlot.Refresh();
        }

        private void RenderTrendChart()
        {
            var plot = TrendPlot.Plot;
            plot.Clear();
            plot.Title(Strings.Analytics_Msg_ConfirmedSpecimensMonth);
            plot.Axes.Left.Label.Text = Strings.Analytics_Specimens;
            Themes.ChartTheme.Apply(plot, this);

            var points = _vm?.Trend.ToList() ?? new();
            if (points.Count == 0)
            {
                ShowEmptyChart(plot, Strings.Analytics_Msg_NoMonthlyTrendRange);
                TrendPlot.Refresh();
                return;
            }

            var bars = points.Select((p, i) => new Bar
            {
                Position = i,
                Value = p.SpecimenCount,
                FillColor = Themes.ChartTheme.Series(this, 5, "#00838F")
            }).ToList();
            plot.Add.Bars(bars);

            var ticks = points.Select((p, i) => new Tick(i, p.MonthLabel)).ToArray();
            plot.Axes.Bottom.TickGenerator = new NumericManual(ticks);
            plot.Axes.Bottom.TickLabelStyle.Rotation = 45;
            plot.Axes.Bottom.TickLabelStyle.Alignment = Alignment.UpperRight;
            plot.Axes.Left.Min = 0;
            plot.Axes.Margins(left: 0.05, right: 0.05, bottom: 0.2, top: 0.05);
            TrendPlot.Refresh();
        }

        private static void ShowEmptyChart(Plot plot, string title)
        {
            plot.Title(title);
            plot.Axes.Bottom.Label.Text = "";
            plot.Axes.Left.Label.Text = "";
            plot.Axes.Bottom.TickGenerator = new NumericManual();
            plot.Axes.Left.TickGenerator = new NumericManual();
            plot.Axes.SetLimits(0, 1, 0, 1);
        }
    }
}

using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;
using HemoIQ.Services;
using HemoIQ.ViewModels;
using ScottPlot;
using ScottPlot.TickGenerators;

namespace HemoIQ.Views
{
    public partial class SpecimensView : UserControl
    {
        private SpecimensViewModel? _vm;

        /// <summary>Follows the theme's chart background so the titer chart re-renders on a theme switch (#31).</summary>
        private static readonly System.Windows.DependencyProperty ChartThemeProperty =
            Themes.ChartTheme.RegisterTrackTheme<SpecimensView>((d, _) => ((SpecimensView)d).DrawTiterChart());

        public SpecimensView()
        {
            InitializeComponent();
            SetResourceReference(ChartThemeProperty, Themes.ChartTheme.TrackThemeProperty);
            DataContextChanged += (_, _) =>
            {
                if (_vm != null) _vm.TiterHistoryChanged -= OnTiterHistoryChanged;
                _vm = DataContext as SpecimensViewModel;
                if (_vm != null) _vm.TiterHistoryChanged += OnTiterHistoryChanged;
                DrawTiterChart();
            };
        }

        private void SpecimensGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (DataContext is SpecimensViewModel vm && vm.EditCommand.CanExecute(null))
                vm.EditCommand.Execute(null);
        }

        private void OnTiterHistoryChanged(object? sender, System.EventArgs e) => DrawTiterChart();

        /// <summary>Titer (log2 scale: 1:1 = 0, 1:16 = 4) by collection date, one line per antibody and method.</summary>
        private void DrawTiterChart()
        {
            if (TiterPlot == null) return;
            var plot = TiterPlot.Plot;
            plot.Clear();
            Themes.ChartTheme.Apply(plot, this);
            var history = _vm?.TiterHistory.ToList() ?? new();
            if (history.Count == 0)
            {
                TiterPlot.Refresh();
                return;
            }
            var dates = history.Select(h => h.CollectionDate).Distinct().OrderBy(d => d, System.StringComparer.Ordinal).ToList();
            foreach (var group in history.GroupBy(h => (h.Antibody, Method: h.Method.ToUpperInvariant())))
            {
                var points = group.OrderBy(h => h.CollectionDate, System.StringComparer.Ordinal).ToList();
                var xs = points.Select(p => (double)dates.IndexOf(p.CollectionDate)).ToArray();
                var ys = points.Select(p => System.Math.Log2(p.Titer)).ToArray();
                var line = plot.Add.Scatter(xs, ys);
                line.LegendText = $"{group.Key.Antibody} ({points[0].Method})";
                line.MarkerSize = 6;
                var critical = points[0].CriticalTiter;
                if (critical is int c)
                {
                    var h = plot.Add.HorizontalLine(System.Math.Log2(c));
                    h.LinePattern = LinePattern.Dashed;
                    h.Color = Themes.ChartTheme.Get(this, "ChartCritical", Colors.Red.WithAlpha(0.6));
                }
            }
            var xTicks = new NumericManual();
            for (int i = 0; i < dates.Count; i++) xTicks.AddMajor(i, dates[i].Length >= 10 ? dates[i][2..10] : dates[i]);
            plot.Axes.Bottom.TickGenerator = xTicks;
            var yTicks = new NumericManual();
            for (int i = 0; i <= 12; i += 2) yTicks.AddMajor(i, "1:" + (1 << i).ToString(System.Globalization.CultureInfo.InvariantCulture));
            plot.Axes.Left.TickGenerator = yTicks;
            plot.Axes.SetLimitsY(-0.5, System.Math.Max(8, history.Max(h => System.Math.Log2(h.Titer)) + 1));
            plot.Axes.SetLimitsX(-0.5, dates.Count - 0.5);
            plot.ShowLegend(Alignment.UpperLeft);
            TiterPlot.Refresh();
        }
    }
}

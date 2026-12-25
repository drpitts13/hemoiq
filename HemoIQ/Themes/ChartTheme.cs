using System.Windows;
using System.Windows.Media;
using ScottPlot;

namespace HemoIQ.Themes
{
    /// <summary>
    /// ScottPlot charts follow the theme (#31): figure and data background, axes, ticks, titles, grid
    /// and legend take the theme's chart brushes. The Light values are ScottPlot's own defaults, so
    /// charts look as before. A view re-renders its charts when <c>ChartBackground</c> changes
    /// (see <see cref="TrackThemeProperty"/>).
    /// </summary>
    public static class ChartTheme
    {
        /// <summary>A theme colour as a ScottPlot colour, or <paramref name="fallback"/> outside the application (tests).</summary>
        public static ScottPlot.Color Get(FrameworkElement source, string key, ScottPlot.Color fallback) =>
            source.TryFindResource(key) is SolidColorBrush b
                ? new ScottPlot.Color(b.Color.R, b.Color.G, b.Color.B, b.Color.A)
                : fallback;

        /// <summary>Chart series colour <paramref name="index"/> (repeats after ten).</summary>
        public static ScottPlot.Color Series(FrameworkElement source, int index, string lightHex) =>
            Get(source, "ChartSeries" + (index % 10).ToString(System.Globalization.CultureInfo.InvariantCulture), ScottPlot.Color.FromHex(lightHex));

        public static void Apply(Plot plot, FrameworkElement source)
        {
            var background = Get(source, "ChartBackground", ScottPlot.Colors.White);
            var text = Get(source, "ChartText", ScottPlot.Colors.Black);
            plot.FigureBackground.Color = background;
            plot.DataBackground.Color = background;
            plot.Axes.Color(text);
            plot.Grid.MajorLineColor = Get(source, "ChartGrid", ScottPlot.Colors.Black.WithOpacity(0.1));
            plot.Legend.BackgroundColor = background;
            plot.Legend.FontColor = text;
            plot.Legend.OutlineColor = text;
        }

        /// <summary>
        /// A property a view points at the ChartBackground brush (SetResourceReference) so its callback
        /// runs when the theme changes; the view re-renders its charts there.
        /// </summary>
        public static DependencyProperty RegisterTrackTheme<TOwner>(PropertyChangedCallback onThemeChanged) where TOwner : DependencyObject =>
            DependencyProperty.Register("ChartThemeBrush", typeof(object), typeof(TOwner), new PropertyMetadata(null, onThemeChanged));

        /// <summary>The resource key a chart view tracks.</summary>
        public const string TrackThemeProperty = "ChartBackground";
    }
}

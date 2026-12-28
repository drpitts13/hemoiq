using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HemoIQ.Services;

namespace HemoIQ.Views
{
    /// <summary>
    /// Per-user layout memory (round 2 #43) for the main window: data-grid column widths and order,
    /// splitter positions, the selected sub-tab and the grid zoom of every screen, kept in the
    /// signed-in user's <see cref="UserLayout"/> (user-state.json, not lab settings). Elements are
    /// found by walking a screen when it is first shown; each is restored once, and its layout is
    /// captured again when it leaves the screen and when the window closes. Reset puts every
    /// tracked element back to the layout it had before anything was restored.
    /// Grid zoom: Ctrl+mouse wheel, Ctrl+Plus, Ctrl+Minus and Ctrl+0 on any tracked grid.
    /// </summary>
    public sealed class LayoutMemory
    {
        public const double MinZoom = 0.75;
        public const double MaxZoom = 2.0;
        public const double ZoomStep = 0.1;

        private sealed class Tracked
        {
            public required FrameworkElement Element { get; init; }
            public required string Key { get; init; }
            public required string Default { get; init; }
        }

        private readonly UserLayout _layout;
        private readonly List<Tracked> _tracked = new();
        private readonly HashSet<FrameworkElement> _seen = new();

        public LayoutMemory(UserLayout layout)
        {
            _layout = layout ?? throw new ArgumentNullException(nameof(layout));
        }

        public UserLayout Layout => _layout;

        /// <summary>The keys of the elements tracked so far (for tests and diagnostics).</summary>
        public IReadOnlyList<string> TrackedKeys => _tracked.Select(t => t.Key).ToList();

        // ── Finding elements ──────────────────────────────────────────────────

        /// <summary>
        /// Tracks the grids, splitter grids and tab controls under <paramref name="scope"/> not seen
        /// before, restoring what the user left. Safe to call again: new elements (a sub-tab shown
        /// later) are added, known ones are left alone.
        /// </summary>
        public void Attach(FrameworkElement scope, string scopeName)
        {
            var counters = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var element in Descendants(scope).OfType<FrameworkElement>())
            {
                var kind = element switch
                {
                    DataGrid => "grid",
                    TabControl => "tabs",
                    Grid g when g.Children.OfType<GridSplitter>().Any() => "split",
                    _ => null,
                };
                if (kind == null) continue;
                var anchor = Anchor(element, scope);
                var counterKey = $"{kind}:{anchor}";
                counters.TryGetValue(counterKey, out var ordinal);
                counters[counterKey] = ordinal + 1;
                if (_seen.Contains(element)) continue;
                var identity = !string.IsNullOrEmpty(element.Name) ? element.Name
                    : AutomationProperties.GetName(element) is { Length: > 0 } a11y ? a11y
                    : ordinal.ToString(CultureInfo.InvariantCulture);
                var key = $"{scopeName}/{anchor}{kind}:{identity}";
                Track(element, key);
            }
        }

        /// <summary>Tracks one element under an explicit key (also used by tests).</summary>
        public void Track(FrameworkElement element, string key)
        {
            if (!_seen.Add(element)) return;
            var tracked = new Tracked { Element = element, Key = key, Default = Capture(element) };
            _tracked.Add(tracked);
            var saved = _layout.Get(key);
            if (saved != null) Apply(element, saved);
            switch (element)
            {
                case DataGrid grid:
                    var zoom = ParseZoom(_layout.Get(key + "#zoom"));
                    SetZoom(grid, zoom);
                    grid.PreviewMouseWheel += OnGridWheel;
                    grid.PreviewKeyDown += OnGridKeyDown;
                    break;
                case TabControl tabs:
                    tabs.SelectionChanged += (_, e) =>
                    {
                        if (e.Source != tabs) return;
                        _layout.Set(key, Capture(tabs));
                        // A sub-tab's content is built when it is first shown.
                        tabs.Dispatcher.BeginInvoke(() =>
                        {
                            if (tabs.SelectedContent is FrameworkElement content) AttachUnder(tabs, content);
                        }, System.Windows.Threading.DispatcherPriority.Loaded);
                    };
                    break;
            }
            element.Unloaded += (_, _) => CaptureOne(tracked);
        }

        private void AttachUnder(TabControl tabs, FrameworkElement content)
        {
            var owner = _tracked.FirstOrDefault(t => ReferenceEquals(t.Element, tabs));
            if (owner == null) return;
            var scopeName = owner.Key[..owner.Key.IndexOf('/', StringComparison.Ordinal)];
            var root = ScopeRoot(tabs);
            Attach(root, scopeName);
        }

        private static FrameworkElement ScopeRoot(FrameworkElement element)
        {
            FrameworkElement root = element;
            for (DependencyObject? d = element; d != null; d = VisualTreeHelper.GetParent(d))
            {
                if (d is UserControl or Window) return (FrameworkElement)d;
                if (d is FrameworkElement fe) root = fe;
            }
            return root;
        }

        /// <summary>The ancestor tab headers and names between the scope and the element, so an unnamed element's ordinal is local.</summary>
        private static string Anchor(DependencyObject element, DependencyObject scope)
        {
            var parts = new List<string>();
            for (var d = VisualTreeHelper.GetParent(element); d != null && !ReferenceEquals(d, scope); d = VisualTreeHelper.GetParent(d))
            {
                if (d is TabItem { Header: string header }) parts.Add(header);
                else if (d is FrameworkElement { Name.Length: > 0 } named && d is not ContentPresenter) parts.Add(named.Name);
            }
            parts.Reverse();
            return parts.Count == 0 ? "" : string.Join("/", parts) + "/";
        }

        private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                yield return child;
                // Grids inside a data grid's rows are cell content, not screen layout.
                if (child is DataGrid) continue;
                foreach (var deeper in Descendants(child)) yield return deeper;
            }
        }

        // ── Capture, restore, reset ───────────────────────────────────────────

        private void CaptureOne(Tracked tracked)
        {
            _layout.Set(tracked.Key, Capture(tracked.Element));
            _layout.Save();
        }

        /// <summary>Stores the current layout of every tracked element (window closing).</summary>
        public void CaptureAll()
        {
            foreach (var t in _tracked) _layout.Set(t.Key, Capture(t.Element));
            _layout.Save();
        }

        /// <summary>Forgets the user's layout and puts every tracked element back to its default.</summary>
        public void ResetAll()
        {
            foreach (var t in _tracked)
            {
                Apply(t.Element, t.Default);
                if (t.Element is DataGrid grid) SetZoom(grid, 1.0);
            }
            _layout.Reset();
        }

        internal sealed record ColumnState(string Id, string Unit, double Value, int DisplayIndex);

        internal sealed record SplitState(List<string> Rows, List<string> Columns);

        /// <summary>The element's layout as stored text.</summary>
        public static string Capture(FrameworkElement element) => element switch
        {
            DataGrid grid => JsonSerializer.Serialize(grid.Columns.Select((c, i) =>
                new ColumnState(ColumnId(c, i), c.Width.UnitType.ToString(), c.Width.UnitType == DataGridLengthUnitType.Star ? c.Width.Value : c.ActualWidth,
                    c.DisplayIndex)).ToList()),
            // A tab control not shown yet has no selection; it will show its first tab.
            TabControl tabs => Math.Max(0, tabs.SelectedIndex).ToString(CultureInfo.InvariantCulture),
            Grid g => JsonSerializer.Serialize(new SplitState(
                g.RowDefinitions.Select(r => Length(r.Height)).ToList(),
                g.ColumnDefinitions.Select(c => Length(c.Width)).ToList())),
            _ => "",
        };

        /// <summary>Applies stored text to the element. Text that does not fit the element (columns changed, wrong counts) is ignored.</summary>
        public static void Apply(FrameworkElement element, string saved)
        {
            try
            {
                switch (element)
                {
                    case DataGrid grid:
                        ApplyColumns(grid, JsonSerializer.Deserialize<List<ColumnState>>(saved) ?? new());
                        break;
                    case TabControl tabs:
                        if (int.TryParse(saved, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) &&
                            index >= 0 && index < tabs.Items.Count && tabs.Items[index] is not TabItem { IsEnabled: false })
                            tabs.SelectedIndex = index;
                        break;
                    case Grid g:
                        var split = JsonSerializer.Deserialize<SplitState>(saved);
                        if (split == null) break;
                        if (split.Rows.Count == g.RowDefinitions.Count)
                            for (var i = 0; i < split.Rows.Count; i++)
                                if (ParseLength(split.Rows[i]) is GridLength h) g.RowDefinitions[i].Height = h;
                        if (split.Columns.Count == g.ColumnDefinitions.Count)
                            for (var i = 0; i < split.Columns.Count; i++)
                                if (ParseLength(split.Columns[i]) is GridLength w) g.ColumnDefinitions[i].Width = w;
                        break;
                }
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
            {
                AppLog.Info($"Saved layout not applied: {ex.Message}");
            }
        }

        private static void ApplyColumns(DataGrid grid, List<ColumnState> saved)
        {
            var columns = grid.Columns.Select((c, i) => (Column: c, Id: ColumnId(c, i))).ToList();
            foreach (var (column, id) in columns)
            {
                var state = saved.FirstOrDefault(s => s.Id == id);
                if (state == null || !column.CanUserResize) continue;
                if (state.Unit == nameof(DataGridLengthUnitType.Star) && state.Value > 0)
                    column.Width = new DataGridLength(state.Value, DataGridLengthUnitType.Star);
                else if (state.Unit is nameof(DataGridLengthUnitType.Pixel) or nameof(DataGridLengthUnitType.Auto)
                             or nameof(DataGridLengthUnitType.SizeToCells) or nameof(DataGridLengthUnitType.SizeToHeader)
                         && state.Value >= 8 && state.Value <= 4000 && column.Width.UnitType == DataGridLengthUnitType.Pixel)
                    column.Width = new DataGridLength(state.Value);
            }
            // The order is restored only when the grid still has exactly the columns it had.
            var ids = columns.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
            if (!grid.CanUserReorderColumns || saved.Count != columns.Count || !saved.All(s => ids.Contains(s.Id))) return;
            if (saved.Select(s => s.DisplayIndex).Distinct().Count() != saved.Count) return;
            if (saved.Any(s => s.DisplayIndex < 0 || s.DisplayIndex >= columns.Count)) return;
            foreach (var state in saved.OrderBy(s => s.DisplayIndex))
            {
                var column = columns.First(c => c.Id == state.Id).Column;
                if (column.DisplayIndex != state.DisplayIndex) column.DisplayIndex = state.DisplayIndex;
            }
        }

        /// <summary>A column's identity across sessions: its header text (antigen columns: the antigen), else its position.</summary>
        internal static string ColumnId(DataGridColumn column, int index) => column.Header switch
        {
            string s when s.Length > 0 => s,
            AntigenColumnHeader a => "antigen:" + a.Antigen,
            TextBlock t when t.Text.Length > 0 => t.Text,
            _ => column.SortMemberPath is { Length: > 0 } path ? "path:" + path : "#" + index.ToString(CultureInfo.InvariantCulture),
        };

        private static string Length(GridLength l) => l.GridUnitType switch
        {
            GridUnitType.Star => l.Value.ToString("R", CultureInfo.InvariantCulture) + "*",
            GridUnitType.Auto => "Auto",
            _ => l.Value.ToString("R", CultureInfo.InvariantCulture),
        };

        public static GridLength? ParseLength(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            if (text == "Auto") return GridLength.Auto;
            var star = text.EndsWith('*');
            var number = star ? text[..^1] : text;
            if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || v < 0 || v > 10000 || double.IsNaN(v))
                return null;
            return new GridLength(v, star ? GridUnitType.Star : GridUnitType.Pixel);
        }

        // ── Grid zoom ─────────────────────────────────────────────────────────

        public static double ParseZoom(string? text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var z) ? ClampZoom(z) : 1.0;

        public static double ClampZoom(double zoom) =>
            double.IsNaN(zoom) ? 1.0 : Math.Round(Math.Clamp(zoom, MinZoom, MaxZoom), 2);

        public static double ZoomOf(FrameworkElement grid) =>
            grid.LayoutTransform is ScaleTransform s ? s.ScaleX : 1.0;

        public static void SetZoom(FrameworkElement grid, double zoom)
        {
            zoom = ClampZoom(zoom);
            grid.LayoutTransform = Math.Abs(zoom - 1.0) < 0.001 ? Transform.Identity : new ScaleTransform(zoom, zoom);
        }

        /// <summary>Zooms a tracked grid by <paramref name="steps"/> (0 resets) and remembers it.</summary>
        public void Zoom(DataGrid grid, int steps)
        {
            var tracked = _tracked.FirstOrDefault(t => ReferenceEquals(t.Element, grid));
            var zoom = steps == 0 ? 1.0 : ZoomOf(grid) + steps * ZoomStep;
            SetZoom(grid, zoom);
            if (tracked != null)
            {
                var value = ZoomOf(grid);
                _layout.Set(tracked.Key + "#zoom", Math.Abs(value - 1.0) < 0.001 ? null : value.ToString("0.##", CultureInfo.InvariantCulture));
            }
        }

        private void OnGridWheel(object sender, MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 || sender is not DataGrid grid) return;
            Zoom(grid, e.Delta > 0 ? 1 : -1);
            e.Handled = true;
        }

        private void OnGridKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.Control || sender is not DataGrid grid) return;
            var steps = e.Key switch
            {
                Key.OemPlus or Key.Add => 1,
                Key.OemMinus or Key.Subtract => -1,
                Key.D0 or Key.NumPad0 => 0,
                _ => (int?)null,
            };
            if (steps is not int s) return;
            Zoom(grid, s);
            e.Handled = true;
        }

        // ── Window bounds ─────────────────────────────────────────────────────

        public const string WindowKey = "MainWindow/bounds";

        public static string FormatBounds(Rect bounds, bool maximized) =>
            string.Join(",", new[] { bounds.Left, bounds.Top, bounds.Width, bounds.Height }
                .Select(v => Math.Round(v).ToString(CultureInfo.InvariantCulture))) + (maximized ? ",max" : "");

        /// <summary>Parses stored bounds; false when they are malformed, too small, or off every screen of <paramref name="screen"/>.</summary>
        public static bool TryParseBounds(string? text, Rect screen, out Rect bounds, out bool maximized)
        {
            bounds = Rect.Empty;
            maximized = false;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = text.Split(',');
            if (parts.Length is not (4 or 5)) return false;
            var values = new double[4];
            for (var i = 0; i < 4; i++)
                if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) || double.IsNaN(values[i]))
                    return false;
            if (values[2] < 400 || values[3] < 300) return false;
            bounds = new Rect(values[0], values[1], values[2], values[3]);
            maximized = parts.Length == 5 && parts[4] == "max";
            // At least a corner's worth of the window must be on the screen, or it could not be reached.
            var visible = Rect.Intersect(bounds, screen);
            return !visible.IsEmpty && visible.Width >= 100 && visible.Height >= 50;
        }
    }
}

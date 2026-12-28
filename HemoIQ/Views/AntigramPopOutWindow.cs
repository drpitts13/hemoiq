using HemoIQ.Resources;
using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.ViewModels;

namespace HemoIQ.Views
{
    /// <summary>
    /// The pop-out antigram: the current panel's antigen typing with the grades entered on the Reactions
    /// tab, read-only. It binds to the same <see cref="ReactionsViewModel"/> rows as the grid, so an edit,
    /// an undo or a new specimen, panel or run selection shows here at once.
    /// </summary>
    public sealed class AntigramPopOutView : UserControl
    {
        private readonly ReactionsViewModel _vm;
        private readonly TextBlock _title;
        private readonly TextBlock _note;

        /// <summary>The antigram grid (read-only).</summary>
        public DataGrid Grid { get; }

        public AntigramPopOutView(ReactionsViewModel vm)
        {
            _vm = vm;
            DataContext = vm;
            HemoIQ.Help.Help.SetTopic(this, "reactions");
            _title = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2), TextWrapping = TextWrapping.Wrap };
            _note = new TextBlock
            {
                FontSize = 11,
                Margin = new Thickness(0, 0, 0, 6),
                TextWrapping = TextWrapping.Wrap,
                Text = Strings.AntigramPopOutWindow_Msg_ReadOnlyViewReactionsTabGrades +
                       Strings.AntigramPopOutWindow_Msg_SlashesMarkAntigensNonreactiveCellCan,
            };
            _note.SetResourceReference(TextBlock.ForegroundProperty, "SubtleText");
            Grid = new DataGrid
            {
                IsReadOnly = true,
                AutoGenerateColumns = false,
                CanUserAddRows = false,
                CanUserDeleteRows = false,
                GridLinesVisibility = DataGridGridLinesVisibility.All,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                SelectionUnit = DataGridSelectionUnit.FullRow,
                FontSize = 13.75,
                RowHeight = 28,
            };
            Grid.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(ReactionsViewModel.Rows)));
            var panel = new DockPanel { Margin = new Thickness(8) };
            DockPanel.SetDock(_title, Dock.Top);
            DockPanel.SetDock(_note, Dock.Top);
            panel.Children.Add(_title);
            panel.Children.Add(_note);
            panel.Children.Add(Grid);
            Content = panel;

            Rebuild();
            vm.PropertyChanged += OnViewModelChanged;
            vm.Rows.CollectionChanged += OnRowsChanged;
            AppSettings.Changed += OnSettingsChanged;
            Unloaded += (_, _) => Detach();
        }

        /// <summary>"2026-002 · Panel A · Untreated — 11 cells", the window title.</summary>
        public string TitleText { get; private set; } = string.Empty;

        public event EventHandler? TitleChanged;

        public void Detach()
        {
            _vm.PropertyChanged -= OnViewModelChanged;
            _vm.Rows.CollectionChanged -= OnRowsChanged;
            AppSettings.Changed -= OnSettingsChanged;
        }

        private void OnSettingsChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Rebuild);

        private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateTitle();

        private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(ReactionsViewModel.AntigenDisplayOrder) or nameof(ReactionsViewModel.ExtraAntigens)
                or nameof(ReactionsViewModel.ShowAntigramDosage))
                Rebuild();
            else if (e.PropertyName is nameof(ReactionsViewModel.SelectedSpecimen) or nameof(ReactionsViewModel.SelectedPanel)
                     or nameof(ReactionsViewModel.SelectedRun))
                UpdateTitle();
        }

        private void UpdateTitle()
        {
            var parts = new[] { _vm.SelectedSpecimen?.AccessionNumber, _vm.SelectedRun?.PanelName ?? _vm.SelectedPanel?.Name, _vm.SelectedRun?.DisplayLabel }
                .Where(s => !string.IsNullOrWhiteSpace(s));
            var text = string.Join(" · ", parts);
            TitleText = text.Length == 0 ? Strings.AntigramPopOutWindow_Msg_AntigramNoSpecimenSelected : $"{text} — {_vm.Rows.Count} cell(s)";
            _title.Text = TitleText;
            TitleChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Cell, antigen columns in the grid's order, then the grade columns under the lab's method names.</summary>
        private void Rebuild()
        {
            Grid.Columns.Clear();
            Grid.Columns.Add(new DataGridTextColumn { Header = "Cell", Binding = new Binding(nameof(ReactionRow.CellNumber)), Width = 60 });
            foreach (var ag in _vm.AntigenDisplayOrder)
                Grid.Columns.Add(ReactionsView.CreateAntigenColumn(ag, ag, null));
            var names = ReactionsViewModel.CurrentMethodNames;
            void Phase(string key, string path, bool cc = false) =>
                Grid.Columns.Add(new DataGridTextColumn
                {
                    Header = names.Label(key),
                    Binding = new Binding(path) { Mode = BindingMode.OneWay },
                    Width = 70,
                    CellStyle = ReactionsView.CreateGradeCellStyle(path, cc),
                });
            Phase("IS", nameof(ReactionRow.IS));
            Phase("C37", nameof(ReactionRow.C37));
            Phase("AHG", nameof(ReactionRow.AHG));
            foreach (var extra in ExtraPhaseParser.Parse(AppSettings.Current.ExtraPhases))
                Phase(extra, $"Extra[{extra}].Value");
            Phase("CC", nameof(ReactionRow.CC), cc: true);
            Grid.Columns.Add(new DataGridTextColumn
            {
                Header = Strings.AntigramPopOutWindow_Msg_RuledOut,
                Binding = new Binding(nameof(ReactionRow.RuledOutNote)) { Mode = BindingMode.OneWay },
                Width = DataGridLength.Auto,
                MinWidth = 120,
            });
            UpdateTitle();
        }
    }

    /// <summary>
    /// The non-modal, resizable window around <see cref="AntigramPopOutView"/>. Owned by the main window, so it
    /// closes with it; its position and size are kept in <see cref="LabSettings.AntigramWindowBounds"/>.
    /// </summary>
    public sealed class AntigramPopOutWindow : Window
    {
        public AntigramPopOutView View { get; }

        public AntigramPopOutWindow(ReactionsViewModel vm)
        {
            View = new AntigramPopOutView(vm);
            Content = View;
            Width = 1000;
            Height = 520;
            MinWidth = 360;
            MinHeight = 200;
            ResizeMode = ResizeMode.CanResize;
            ShowInTaskbar = true;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Title = Strings.AntigramPopOutWindow_Msg_HemoIQAntigram + View.TitleText;
            View.TitleChanged += (_, _) => Title = Strings.AntigramPopOutWindow_Msg_HemoIQAntigram + View.TitleText;
            if (TryParseBounds(AppSettings.Current.AntigramWindowBounds, out var bounds) && IsOnScreen(bounds))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = bounds.Left;
                Top = bounds.Top;
                Width = bounds.Width;
                Height = bounds.Height;
            }
            Closing += (_, _) => SaveBounds();
            Closed += (_, _) => View.Detach();
        }

        /// <summary>Shows the pop-out for <paramref name="vm"/>, or brings an open one forward.</summary>
        public static AntigramPopOutWindow ShowFor(ReactionsViewModel vm, Window? owner, AntigramPopOutWindow? existing)
        {
            if (existing != null && existing.IsLoaded)
            {
                if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
                existing.Activate();
                return existing;
            }
            var window = new AntigramPopOutWindow(vm);
            if (owner != null && owner.IsLoaded) window.Owner = owner;
            window.Show();
            return window;
        }

        private void SaveBounds()
        {
            var r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            if (r.IsEmpty || double.IsNaN(r.Left) || r.Width < 1) return;
            var text = FormatBounds(r);
            if (text == AppSettings.Current.AntigramWindowBounds) return;
            AppSettings.Current.AntigramWindowBounds = text;
            SettingsService.Save();
        }

        public static string FormatBounds(Rect r) =>
            string.Join(",", new[] { r.Left, r.Top, r.Width, r.Height }.Select(v => Math.Round(v).ToString(CultureInfo.InvariantCulture)));

        public static bool TryParseBounds(string? text, out Rect bounds)
        {
            bounds = Rect.Empty;
            var parts = (text ?? "").Split(',');
            if (parts.Length != 4) return false;
            var values = new double[4];
            for (int i = 0; i < 4; i++)
                if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])) return false;
            if (values[2] < 200 || values[3] < 150) return false;
            bounds = new Rect(values[0], values[1], values[2], values[3]);
            return true;
        }

        /// <summary>True when at least the window's top-left corner area is on the current desktop (monitors can be unplugged).</summary>
        private static bool IsOnScreen(Rect r)
        {
            var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            return screen.IntersectsWith(new Rect(r.Left, r.Top, Math.Min(r.Width, 100), 40));
        }
    }
}

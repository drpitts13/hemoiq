using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using HemoIQ.Services;
using HemoIQ.ViewModels;

namespace HemoIQ.Views
{
    /// <summary>
    /// Antigen +/− mark with a diagonal slash that tracks the row's live grades.
    /// Subscribes to <see cref="ReactionRow"/> so a correction from 0 to a
    /// positive grade removes the slash immediately.
    /// </summary>
    public class AntigenSlashCell : Grid
    {
        public static readonly DependencyProperty AntigenProperty =
            DependencyProperty.Register(
                nameof(Antigen),
                typeof(string),
                typeof(AntigenSlashCell),
                new PropertyMetadata(null, (d, _) => ((AntigenSlashCell)d).Apply()));

        private readonly TextBlock _text;
        private readonly Line _slash;
        private ReactionRow? _row;

        public string? Antigen
        {
            get => (string?)GetValue(AntigenProperty);
            set => SetValue(AntigenProperty, value);
        }

        public AntigenSlashCell()
        {
            ClipToBounds = true;
            DataContextChanged += OnDataContextChanged;
            ToolTipOpening += OnToolTipOpening;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;

            _text = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                FontSize = 13.75,
                FontWeight = FontWeights.SemiBold
            };
            Children.Add(_text);

            _slash = new Line
            {
                X1 = 0,
                Y1 = 1,
                X2 = 1,
                Y2 = 0,
                Stretch = Stretch.Fill,
                StrokeThickness = 1.4,
                IsHitTestVisible = false,
                SnapsToDevicePixels = true,
                Margin = new Thickness(1),
                Visibility = Visibility.Collapsed
            };
            _slash.SetResourceReference(Shape.StrokeProperty, "SlashStroke");
            Children.Add(_slash);
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            Attach(e.NewValue as ReactionRow);
            Apply();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            AppSettings.Changed -= OnSettingsChanged;
            AppSettings.Changed += OnSettingsChanged;
            Attach(DataContext as ReactionRow);
            Apply();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            AppSettings.Changed -= OnSettingsChanged;
            Detach();
        }

        private void OnSettingsChanged(object? sender, EventArgs e) => Apply();

        private void Attach(ReactionRow? row)
        {
            if (ReferenceEquals(_row, row)) return;
            Detach();
            _row = row;
            if (_row != null)
                _row.PropertyChanged += OnRowPropertyChanged;
        }

        private void Detach()
        {
            if (_row == null) return;
            _row.PropertyChanged -= OnRowPropertyChanged;
            _row = null;
        }

        private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is null
                or nameof(ReactionRow.SlashedAntigens)
                or nameof(ReactionRow.IsNegative)
                or nameof(ReactionRow.HasRuleout)
                or nameof(ReactionRow.IS)
                or nameof(ReactionRow.C37)
                or nameof(ReactionRow.AHG))
            {
                Apply();
            }
        }

        /// <summary>A slashed (ruled-out) cell adds why, from Explain Analysis, when its tooltip opens (round 2 #39).</summary>
        private void OnToolTipOpening(object sender, ToolTipEventArgs e)
        {
            if (_row == null || string.IsNullOrEmpty(Antigen)) return;
            ToolTip = ToolTipText(_row, Antigen);
        }

        /// <summary>The cell's tooltip: its typing note, and for a slashed antigen why it was ruled out.</summary>
        public static string ToolTipText(ReactionRow row, string antigen)
        {
            var note = row.AntigenNote(antigen);
            if (!row.SlashedAntigens.Contains(antigen)) return note;
            var why = row.WhyRuledOut(antigen)
                      ?? "No saved analysis explains this rule-out yet. Save & Analyze, then point at the cell again.";
            return WhyTooltip.Compose(note, why);
        }

        private void Apply()
        {
            if (_row == null || string.IsNullOrEmpty(Antigen))
            {
                _text.Text = string.Empty;
                _slash.Visibility = Visibility.Collapsed;
                return;
            }

            _text.Text = _row.DisplayAntigen(Antigen);
            ToolTip = _row.AntigenNote(Antigen);
            _slash.Visibility = _row.SlashedAntigens.Contains(Antigen)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }
}

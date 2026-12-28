using HemoIQ.Resources;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.ViewModels;

namespace HemoIQ.Views
{
    /// <summary>
    /// Bindable header object for each antigen column.
    /// IsRuledOut colours the header red; IsDestroyed greys it out with strikethrough.
    /// </summary>
    public class AntigenColumnHeader : INotifyPropertyChanged
    {
        public string Antigen { get; }
        public string System { get; }
        public string HeaderToolTip { get; }

        private bool _isRuledOut;
        public bool IsRuledOut
        {
            get => _isRuledOut;
            set { _isRuledOut = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRuledOut))); }
        }

        private bool _isDestroyed;
        public bool IsDestroyed
        {
            get => _isDestroyed;
            set { _isDestroyed = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDestroyed))); }
        }

        public AntigenColumnHeader(string antigen)
        {
            Antigen = antigen;
            System = Services.AntigramDisplay.SystemOf(antigen);
            HeaderToolTip = Strings.Format(nameof(Strings.Reactions_Msg_ShowDosageHomozygousHeterozygousPartnerNot), antigen, System);
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public partial class ReactionsView : UserControl
    {
        private bool _columnsInjected;
        private bool _ruledOutColumnAdded;
        private readonly Dictionary<string, AntigenColumnHeader> _antigenHeaders = new();
        private readonly Dictionary<string, DataGridColumn> _antigenColumns = new();
        private readonly List<string> _dynamicAntigenNames = new();
        private readonly List<DataGridColumn> _extraPhaseColumns = new();
        private readonly List<DataGridColumn> _compareExtraColumns = new();
        /// <summary>
        /// The phase each grade column holds (IS, C37, AHG, CC or an extra phase name). Headers show the
        /// lab's method names (Preferences), so code never identifies a column by its header text.
        /// </summary>
        private readonly Dictionary<DataGridColumn, string> _phaseKeys = new();
        private ReactionsViewModel? _vm;
        /// <summary>The open pop-out antigram, if any (one per Reactions tab).</summary>
        private AntigramPopOutWindow? _popOut;

        public ReactionsView()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
            PreviewKeyDown += OnViewPreviewKeyDown;
            ReactionsGrid.AddHandler(PreviewMouseDownEvent, new MouseButtonEventHandler(ReactionsGrid_TouchTap), handledEventsToo: false);
            AppSettings.Changed += (_, _) =>
            {
                // Settings can change on another thread (a background save, or another window's thread):
                // the columns belong to this view's thread.
                if (!Dispatcher.CheckAccess())
                {
                    if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(OnSettingsChanged));
                    return;
                }
                OnSettingsChanged();
            };
        }

        private void OnSettingsChanged()
        {
            {
                if (!_columnsInjected) return;
                RebuildExtraPhaseColumns();
                ApplyPhaseHeadersAndChoices();
                RebuildCompareExtraColumns();
                ApplyCompareColumnHeaders();
            }
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_vm != null)
            {
                _vm.PropertyChanged -= OnViewModelPropertyChanged;
                _vm.Compare.PropertyChanged -= OnComparePropertyChanged;
                _vm.ShowPopOutAntigram = null;
            }
            _vm = e.NewValue as ReactionsViewModel;
            if (_vm != null)
            {
                _vm.PropertyChanged += OnViewModelPropertyChanged;
                _vm.Compare.PropertyChanged += OnComparePropertyChanged;
                var vm = _vm;
                vm.ShowPopOutAntigram = () => _popOut = AntigramPopOutWindow.ShowFor(vm, Window.GetWindow(this), _popOut);
                (vm.PopOutAntigramCommand as RelayCommand)?.RaiseCanExecuteChanged();
                RebuildAntigenColumns();
            }
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ReactionsViewModel.RuledOutAntigens) ||
                e.PropertyName == nameof(ReactionsViewModel.HideRuledOutAntigenColumns))
            {
                ApplyRuledOutToHeaders();
                ApplyAntigenColumnVisibility();
            }
            else if (e.PropertyName == nameof(ReactionsViewModel.DestroyedAntigens))
                ApplyDestroyedToHeaders();
            else if (e.PropertyName == nameof(ReactionsViewModel.AntigenDisplayOrder) ||
                     e.PropertyName == nameof(ReactionsViewModel.ExtraAntigens))
                RebuildAntigenColumns();
            else if (e.PropertyName == nameof(ReactionsViewModel.KeyboardGrading))
                _tokens = null; // read the lab's grade scale again
        }

        private void OnComparePropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(RunCompareViewModel.CompareExtraPhases))
            {
                RebuildCompareExtraColumns();
                ApplyCompareColumnHeaders();
            }
        }

        private void ApplyRuledOutToHeaders()
        {
            if (_vm == null) return;
            foreach (var (ag, header) in _antigenHeaders)
                header.IsRuledOut = _vm.RuledOutAntigens.Contains(ag);
        }

        private void ApplyDestroyedToHeaders()
        {
            if (_vm == null) return;
            foreach (var (ag, header) in _antigenHeaders)
                header.IsDestroyed = _vm.DestroyedAntigens.Contains(ag);
        }

        private void ApplyAntigenColumnVisibility()
        {
            if (_vm == null) return;
            bool hide = _vm.HideRuledOutAntigenColumns;
            foreach (var (ag, col) in _antigenColumns)
            {
                bool ruledOut = _vm.RuledOutAntigens.Contains(ag);
                col.Visibility = hide && ruledOut ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        private void ReactionsGrid_Loaded(object sender, RoutedEventArgs e)
        {
            if (_columnsInjected) return;
            _columnsInjected = true;

            // The four built-in grade columns are declared in XAML with their usual headers.
            foreach (var col in ReactionsGrid.Columns)
            {
                var key = (col.Header as string) switch
                {
                    "IS" => "IS",
                    "37°C" => "C37",
                    "AHG" => "AHG",
                    "CC" => "CC",
                    _ => null,
                };
                if (key != null) _phaseKeys[col] = key;
            }

            RebuildAntigenColumns();
            RebuildExtraPhaseColumns();
            EnsureRuledOutColumn();

            ApplyGradeStylesToPhaseColumns();
            ApplyPhaseHeadersAndChoices();
            RebuildCompareExtraColumns();
            ApplyCompareColumnHeaders();
            ApplyCompareGradeStyles();
            ApplyRuledOutToHeaders();
            ApplyDestroyedToHeaders();
            ApplyAntigenColumnVisibility();
            ReactionsGrid.ContextMenu = BuildGridContextMenu();
        }

        /// <summary>The phase a grade column holds, or null for the cell, antigen and Ruled Out columns.</summary>
        /// <summary>The phase key (IS, C37, AHG, an extra phase, CC) of a grid column, or null.</summary>
        public string? PhaseOf(DataGridColumn? col) => PhaseKey(col);

        private string? PhaseKey(DataGridColumn? col) =>
            col != null && _phaseKeys.TryGetValue(col, out var key) ? key : null;

        /// <summary>Headers from the lab's method names; drop-downs from the lab's grade scale.</summary>
        private void ApplyPhaseHeadersAndChoices()
        {
            var names = ReactionsViewModel.CurrentMethodNames;
            var grades = ReactionsViewModel.ReactionValues;
            foreach (var (col, key) in _phaseKeys)
            {
                col.Header = names.Label(key);
                if (col is DataGridComboBoxColumn combo) combo.ItemsSource = grades;
            }
        }

        private void RebuildAntigenColumns()
        {
            if (!_columnsInjected) return;

            foreach (var name in _dynamicAntigenNames)
            {
                if (_antigenColumns.TryGetValue(name, out var col))
                    ReactionsGrid.Columns.Remove(col);
                _antigenColumns.Remove(name);
                _antigenHeaders.Remove(name);
            }
            _dynamicAntigenNames.Clear();

            if (_vm == null) return;

            var headerTemplate = (DataTemplate)FindResource("AntigenHeaderTemplate");

            int insertIdx = IndexAfterPhaseColumns();
            foreach (var ag in _vm.AntigenDisplayOrder)
            {
                var header = new AntigenColumnHeader(ag);
                _antigenHeaders[ag] = header;
                var col = CreateAntigenColumn(ag, header, headerTemplate);
                ReactionsGrid.Columns.Insert(insertIdx++, col);
                _antigenColumns[ag] = col;
                _dynamicAntigenNames.Add(ag);
            }

            ApplyRuledOutToHeaders();
            ApplyDestroyedToHeaders();
            ApplyAntigenColumnVisibility();
            FreezeThroughPhaseColumns();
        }

        /// <summary>A read-only antigen column: the typing with its rule-out slash, green when antigen-positive.</summary>
        internal static DataGridTemplateColumn CreateAntigenColumn(string antigen, object header, DataTemplate? headerTemplate)
        {
            var positiveBg = Themes.ThemeBrush.Ref("AntigenPositiveBackground");
            var cellStyle = new Style(typeof(DataGridCell));
            foreach (var mark in new[] { "+", "++", "+/?" })
            {
                var posTrigger = new DataTrigger
                {
                    Binding = new Binding($"AntigenValues[{antigen}]"),
                    Value = mark
                };
                posTrigger.Setters.Add(new Setter(BackgroundProperty, positiveBg));
                cellStyle.Triggers.Add(posTrigger);
            }

            return new DataGridTemplateColumn
            {
                Header = header,
                HeaderTemplate = headerTemplate,
                Width = antigen.Length >= 3 ? 52.5 : 47.5,
                IsReadOnly = true,
                CellTemplate = CreateAntigenCellTemplate(antigen),
                CellStyle = cellStyle,
            };
        }

        private int IndexAfterPhaseColumns()
        {
            var cc = ReactionsGrid.Columns.FirstOrDefault(c => PhaseKey(c) == "CC");
            return cc != null ? ReactionsGrid.Columns.IndexOf(cc) + 1 : ReactionsGrid.Columns.Count;
        }

        private void FreezeThroughPhaseColumns()
        {
            ReactionsGrid.FrozenColumnCount = Math.Max(1, IndexAfterPhaseColumns());
        }

        private static DataTemplate CreateAntigenCellTemplate(string antigen)
        {
            var cell = new FrameworkElementFactory(typeof(AntigenSlashCell));
            cell.SetValue(AntigenSlashCell.AntigenProperty, antigen);
            return new DataTemplate { VisualTree = cell };
        }

        private void EnsureRuledOutColumn()
        {
            if (_ruledOutColumnAdded) return;
            _ruledOutColumnAdded = true;

            var ruledOutStyle = new Style(typeof(TextBlock));
            ruledOutStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, Themes.ThemeBrush.Ref("RuledOutNoteText")));
            ruledOutStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));
            ruledOutStyle.Setters.Add(new Setter(TextBlock.FontSizeProperty, 13.75));

            var ruledOutCol = new DataGridTextColumn
            {
                Header = Strings.Reactions_Msg_RuledOut,
                Width = DataGridLength.Auto,
                MinWidth = 150,
                IsReadOnly = true,
                Binding = new Binding("RuledOutNote"),
                ElementStyle = ruledOutStyle,
            };
            ReactionsGrid.Columns.Add(ruledOutCol);
        }

        private void ApplyGradeStylesToPhaseColumns()
        {
            foreach (var col in ReactionsGrid.Columns)
            {
                var key = PhaseKey(col);
                if (key == null) continue;
                col.CellStyle = key switch
                {
                    "IS" or "C37" or "AHG" => CreateGradeCellStyle(key),
                    "CC" => CreateGradeCellStyle("CC", ccColumn: true),
                    _ => CreateGradeCellStyle($"Extra[{key}].Value"),
                };
            }
        }

        private void RebuildExtraPhaseColumns()
        {
            if (!_columnsInjected) return;
            foreach (var col in _extraPhaseColumns)
            {
                ReactionsGrid.Columns.Remove(col);
                _phaseKeys.Remove(col);
            }
            _extraPhaseColumns.Clear();

            var phases = ExtraPhaseParser.Parse(AppSettings.Current.ExtraPhases);
            if (phases.Count == 0)
            {
                FreezeThroughPhaseColumns();
                return;
            }

            var names = ReactionsViewModel.CurrentMethodNames;
            var ahg = ReactionsGrid.Columns.FirstOrDefault(c => PhaseKey(c) == "AHG");
            var insertAt = ahg != null ? ReactionsGrid.Columns.IndexOf(ahg) + 1 : ReactionsGrid.Columns.Count;
            foreach (var phase in phases)
            {
                var col = new DataGridComboBoxColumn
                {
                    Header = names.Label(phase),
                    Width = 90,
                    ItemsSource = ReactionsViewModel.ReactionValues,
                    SelectedItemBinding = new Binding($"Extra[{phase}].Value")
                    {
                        Mode = BindingMode.TwoWay,
                        UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
                    },
                    CellStyle = CreateGradeCellStyle($"Extra[{phase}].Value")
                };
                ReactionsGrid.Columns.Insert(insertAt++, col);
                _extraPhaseColumns.Add(col);
                _phaseKeys[col] = phase;
            }
            FreezeThroughPhaseColumns();
        }

        private void RebuildCompareExtraColumns()
        {
            if (!_columnsInjected) return;
            foreach (var col in _compareExtraColumns)
                CompareGrid.Columns.Remove(col);
            _compareExtraColumns.Clear();

            var phases = _vm?.Compare.CompareExtraPhases
                ?? ExtraPhaseParser.Parse(AppSettings.Current.ExtraPhases);
            if (phases.Count == 0) return;

            var names = ReactionsViewModel.CurrentMethodNames;
            var ccCol = CompareGrid.Columns.FirstOrDefault(c => CompareBindingPath(c) == "LeftCC");
            var insertAt = ccCol != null ? CompareGrid.Columns.IndexOf(ccCol) : CompareGrid.Columns.Count;
            foreach (var phase in phases)
            {
                var left = new DataGridTextColumn
                {
                    Header = CompareReactionRow.GradeHeader(CompareLeftLabel(), names.Label(phase), "This"),
                    Width = 78,
                    Binding = new Binding($"LeftExtra[{phase}]"),
                    CellStyle = CreateGradeCellStyle($"LeftExtra[{phase}]")
                };
                var right = new DataGridTextColumn
                {
                    Header = CompareReactionRow.GradeHeader(CompareRightLabel(), names.Label(phase), "Other"),
                    Width = 78,
                    Binding = new Binding($"RightExtra[{phase}]"),
                    CellStyle = CreateGradeCellStyle($"RightExtra[{phase}]")
                };
                CompareGrid.Columns.Insert(insertAt++, left);
                CompareGrid.Columns.Insert(insertAt++, right);
                _compareExtraColumns.Add(left);
                _compareExtraColumns.Add(right);
            }
        }

        private void ApplyCompareColumnHeaders()
        {
            var left = CompareLeftLabel();
            var right = CompareRightLabel();
            var names = ReactionsViewModel.CurrentMethodNames;
            foreach (var col in CompareGrid.Columns)
            {
                var path = CompareBindingPath(col);
                if (path == null) continue;
                var header = HeaderForComparePath(path, left, right, names);
                if (header == null) continue;
                col.Header = header;
                col.Width = new DataGridLength(Math.Max(78, header.Length * 8.0));
            }
        }

        private string? CompareLeftLabel()
        {
            var label = _vm?.Compare.CompareRows.FirstOrDefault()?.LeftLabel;
            if (string.IsNullOrWhiteSpace(label))
                label = _vm?.SelectedRun?.DisplayLabel;
            return label;
        }

        private string? CompareRightLabel()
        {
            var label = _vm?.Compare.CompareRows.FirstOrDefault()?.RightLabel;
            if (string.IsNullOrWhiteSpace(label))
                label = _vm?.Compare.CompareRun?.DisplayLabel;
            return label;
        }

        private static string? CompareBindingPath(DataGridColumn col) =>
            col is DataGridTextColumn text && text.Binding is Binding binding
                ? binding.Path?.Path
                : null;

        private static string? HeaderForComparePath(string path, string? left, string? right, MethodNames names)
        {
            if (path.StartsWith("LeftExtra[", StringComparison.Ordinal) && path.EndsWith(']'))
                return CompareReactionRow.GradeHeader(left, names.Label(path["LeftExtra[".Length..^1]), "This");
            if (path.StartsWith("RightExtra[", StringComparison.Ordinal) && path.EndsWith(']'))
                return CompareReactionRow.GradeHeader(right, names.Label(path["RightExtra[".Length..^1]), "Other");
            return path switch
            {
                "LeftIS" => CompareReactionRow.GradeHeader(left, names.Label("IS"), "This"),
                "RightIS" => CompareReactionRow.GradeHeader(right, names.Label("IS"), "Other"),
                "LeftC37" => CompareReactionRow.GradeHeader(left, names.Label("C37"), "This"),
                "RightC37" => CompareReactionRow.GradeHeader(right, names.Label("C37"), "Other"),
                "LeftAHG" => CompareReactionRow.GradeHeader(left, names.Label("AHG"), "This"),
                "RightAHG" => CompareReactionRow.GradeHeader(right, names.Label("AHG"), "Other"),
                "LeftCC" => CompareReactionRow.GradeHeader(left, names.Label("CC"), "This"),
                "RightCC" => CompareReactionRow.GradeHeader(right, names.Label("CC"), "Other"),
                _ => null
            };
        }

        private void ApplyCompareGradeStyles()
        {
            foreach (var col in CompareGrid.Columns)
            {
                var path = CompareBindingPath(col);
                if (path == null) continue;
                var stylePath = path is "LeftIS" or "RightIS" or "LeftC37" or "RightC37"
                    or "LeftAHG" or "RightAHG" or "LeftCC" or "RightCC"
                    || path.StartsWith("LeftExtra[", StringComparison.Ordinal)
                    || path.StartsWith("RightExtra[", StringComparison.Ordinal)
                    ? path
                    : null;
                if (stylePath != null)
                    col.CellStyle = CreateGradeCellStyle(stylePath);
            }
        }

        internal static Style CreateGradeCellStyle(string property, bool ccColumn = false)
        {
            var style = new Style(typeof(DataGridCell));
            // Theme brushes (#31); the grade text is always shown, so the colour is never the only cue.
            foreach (var (grade, key) in GradeBrushKeys)
                AddGrade(style, property, grade, key);
            if (ccColumn)
            {
                var invalid = new DataTrigger { Binding = new Binding("IsCcInvalid"), Value = true };
                invalid.Setters.Add(new Setter(BackgroundProperty, Themes.ThemeBrush.Ref("InvalidBackground")));
                invalid.Setters.Add(new Setter(ToolTipProperty, Strings.Reactions_Msg_CheckCellsShouldReactWhenAHG));
                style.Triggers.Add(invalid);
            }
            return style;
        }

        /// <summary>Each grade and the theme key prefix of its colours (Background and Text).</summary>
        public static IReadOnlyList<(string Grade, string Key)> GradeBrushKeys { get; } = new[]
        {
            ("0", "GradeZero"), ("w+", "GradeWeak"), ("1+", "GradeOne"), ("2+", "GradeTwo"), ("3+", "GradeThree"),
            ("4+", "GradeFour"), ("MF", "GradeMixedField"), ("H", "GradeHemolysis"), ("NT", "GradeNotTested"),
        };

        private static void AddGrade(Style style, string property, string grade, string key)
        {
            var trigger = new DataTrigger { Binding = new Binding(property), Value = grade };
            trigger.Setters.Add(new Setter(BackgroundProperty, Themes.ThemeBrush.Ref(key + "Background")));
            trigger.Setters.Add(new Setter(ForegroundProperty, Themes.ThemeBrush.Ref(key + "Text")));
            trigger.Setters.Add(new Setter(FontWeightProperty, FontWeights.SemiBold));
            style.Triggers.Add(trigger);
        }

        private ContextMenu BuildGridContextMenu()
        {
            var menu = new ContextMenu();
            MenuItem Item(string header, string tip, Action click, Func<bool> enabled)
            {
                var item = new MenuItem { Header = header, ToolTip = tip };
                item.Click += (_, _) => click();
                menu.Opened += (_, _) => item.IsEnabled = enabled();
                menu.Items.Add(item);
                return item;
            }
            Item(Strings.Reactions_Msg_UndoGridEditCtrlZ, Strings.Reactions_Msg_UndoLastUnsavedGradeChangePaste,
                () => _vm?.Undo(), () => _vm is { GradesReadOnly: false } vm && vm.History.CanUndo);
            Item(Strings.Reactions_Msg_RedoGridEditCtrlY, Strings.Reactions_Msg_RedoLastUndoneGridEdit,
                () => _vm?.Redo(), () => _vm is { GradesReadOnly: false } vm && vm.History.CanRedo);
            menu.Items.Add(new Separator());
            Item(Strings.Reactions_Msg_ClearCellSGrades, Strings.Reactions_Msg_SetEveryPhaseSelectedCellNT,
                () => { if (ReactionsGrid.CurrentItem is ReactionRow row) _vm?.ClearRowGrades(row); },
                () => _vm is { GradesReadOnly: false } && ReactionsGrid.CurrentItem is ReactionRow);
            Item(Strings.Reactions_Msg_ClearAllGradesGrid, Strings.Reactions_Msg_SetEveryPhaseEveryCellNT,
                () => _vm?.ClearAllGrades(), () => _vm is { GradesReadOnly: false } vm && vm.Rows.Count > 0);
            return menu;
        }

        /// <summary>Ctrl+Z / Ctrl+Y (and Ctrl+Shift+Z) anywhere on the tab except in a text box, which keeps its own undo.</summary>
        private void OnViewPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_vm == null || _vm.GradesReadOnly) return;
            if (Keyboard.FocusedElement is TextBox) return;
            var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            if (!ctrl) return;
            var shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
            if (e.Key == Key.Z && !shift)
            {
                CommitGridEdit();
                _vm.Undo();
                e.Handled = true;
            }
            else if (e.Key == Key.Y || (e.Key == Key.Z && shift))
            {
                CommitGridEdit();
                _vm.Redo();
                e.Handled = true;
            }
        }

        private void CommitGridEdit()
        {
            try { ReactionsGrid.CommitEdit(DataGridEditingUnit.Row, true); }
            catch (InvalidOperationException) { /* nothing being edited */ }
        }

        private static readonly Dictionary<Key, string> GradeKeys = new()
        {
            [Key.D0] = ReactionGrade.Negative, [Key.NumPad0] = ReactionGrade.Negative,
            [Key.D1] = ReactionGrade.One, [Key.NumPad1] = ReactionGrade.One,
            [Key.D2] = ReactionGrade.Two, [Key.NumPad2] = ReactionGrade.Two,
            [Key.D3] = ReactionGrade.Three, [Key.NumPad3] = ReactionGrade.Three,
            [Key.D4] = ReactionGrade.Four, [Key.NumPad4] = ReactionGrade.Four,
            [Key.W] = ReactionGrade.Weak,
            [Key.M] = ReactionGrade.MixedField,
            [Key.H] = ReactionGrade.Hemolysis,
            [Key.N] = ReactionGrade.NotTested,
        };

        /// <summary>
        /// The grade for a shortcut key under the lab's scale: a built-in key (0–4, W, M, H, N) when that grade
        /// is on the scale, else a one-character synonym (letters and digits), else null.
        /// </summary>
        public static string? GradeForKey(Key key, GradeScale scale)
        {
            if (GradeKeys.TryGetValue(key, out var grade))
                return scale.Allows(grade) ? grade : null;
            char? ch = key is >= Key.A and <= Key.Z ? (char)('A' + (key - Key.A))
                : key is >= Key.D5 and <= Key.D9 ? (char)('5' + (key - Key.D5))
                : null;
            return ch == null ? null : scale.ForKey(ch.Value);
        }

        private void ReactionsGrid_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_vm?.GradesReadOnly == true) return; // view-only session: no grade keys or paste
            if (ReactionsGrid.CurrentItem is not ReactionRow row) return;
            var phase = PhaseKey(ReactionsGrid.CurrentColumn);
            if (phase == null) return;

            if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control)
            {
                PasteColumn(row, phase);
                e.Handled = true;
                return;
            }
            if (Keyboard.Modifiers != ModifierKeys.None && Keyboard.Modifiers != ModifierKeys.Shift) return;

            if (_vm?.KeyboardGrading == true && KeyboardGradingKeyDown(e.Key, row, phase))
            {
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Delete)
            {
                row.SetGrade(phase, ReactionGrade.NotTested);
                e.Handled = true;
                return;
            }

            // In keyboard grading mode the typed characters arrive as text (ReactionsGrid_PreviewTextInput).
            var grade = _vm?.KeyboardGrading == true ? null : GradeForKey(e.Key, ReactionsViewModel.CurrentScale);
            if (grade != null)
            {
                row.SetGrade(phase, grade);
                MoveToNextPhase();
                e.Handled = true;
                return;
            }

            if (e.Key is Key.Enter or Key.Return)
            {
                MoveToNextPhase();
                e.Handled = true;
            }
        }

        /// <summary>
        /// Ctrl+V on a phase cell: pastes a copied column of grades into that phase from the
        /// selected cell down. All-or-nothing; unsaved until Save; one undo step.
        /// </summary>
        private void PasteColumn(ReactionRow start, string phase)
        {
            var rows = ReactionsGrid.Items.OfType<ReactionRow>().ToList();
            var targets = rows.Skip(Math.Max(0, rows.IndexOf(start))).ToList();
            var phases = PhasesFrom(phase);
            var scale = ReactionsViewModel.CurrentScale;
            var names = ReactionsViewModel.CurrentMethodNames;
            var text = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
            var result = GradePaste.ParseBlock(text, targets.Count, phases.Count, scale);
            if (!result.Ok)
            {
                MessageBox.Show(GradePaste.ErrorMessage(result, scale), Strings.Reactions_Msg_PasteGrades, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var changes = new List<string>();
            for (int c = 0; c < result.Columns; c++)
            {
                var pasted = result.Rows.Select(r => r[c]).ToList();
                var current = targets.Take(pasted.Count).Select(r => r.GetGrade(phases[c])).ToList();
                changes.AddRange(GradePaste.Overwrites(current, pasted)
                    .Select(i => $"cell {targets[i].CellNumber} {names.Label(phases[c])} {current[i]} → {pasted[i]}"));
            }
            if (changes.Count > 0 && MessageBox.Show(
                    Strings.Format(nameof(Strings.Reactions_Msg_CellSAlreadyHaveDifferentGrade), changes.Count) +
                    string.Join(", ", changes.Take(10)) + (changes.Count > 10 ? ", …" : "") + Strings.Reactions_Msg_ReplaceThem,
                    Strings.Reactions_Msg_PasteGrades, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            using (_vm?.BeginEditBatch())
                for (int i = 0; i < result.Rows.Count; i++)
                    for (int c = 0; c < result.Columns; c++)
                        targets[i].SetGrade(phases[c], result.Rows[i][c]);
            _vm?.NotePaste(result.Rows.Count * result.Columns, string.Join(", ", phases.Take(result.Columns).Select(names.Label)),
                targets[0].CellNumber, targets[result.Rows.Count - 1].CellNumber);
        }

        /// <summary>Phase keys as shown on screen (columns can be reordered), from <paramref name="phase"/> rightward.</summary>
        private List<string> PhasesFrom(string phase)
        {
            var shown = ReactionsGrid.Columns
                .Where(c => c.Visibility == Visibility.Visible)
                .OrderBy(c => c.DisplayIndex)
                .Select(PhaseKey)
                .OfType<string>()
                .ToList();
            var at = shown.IndexOf(phase);
            return at < 0 ? new List<string> { phase } : shown.Skip(at).ToList();
        }

        private void MoveToNextPhase()
        {
            var current = ReactionsGrid.CurrentColumn;
            var item = ReactionsGrid.CurrentItem;
            if (current == null || item == null) return;

            var order = new List<string> { "IS", "C37", "AHG" };
            order.AddRange(ExtraPhaseParser.Parse(AppSettings.Current.ExtraPhases));
            order.Add("CC");
            int idx = order.IndexOf(PhaseKey(current) ?? "");
            if (idx < 0) return;

            if (idx < order.Count - 1)
            {
                var next = FindColumn(order[idx + 1]);
                if (next != null)
                    ReactionsGrid.CurrentCell = new DataGridCellInfo(item, next);
                return;
            }

            int rowIndex = ReactionsGrid.Items.IndexOf(item);
            if (rowIndex >= 0 && rowIndex < ReactionsGrid.Items.Count - 1)
            {
                var nextItem = ReactionsGrid.Items[rowIndex + 1];
                var isCol = FindColumn("IS");
                if (isCol != null)
                    ReactionsGrid.CurrentCell = new DataGridCellInfo(nextItem, isCol);
            }
        }

        private DataGridColumn? FindColumn(string phase) =>
            _phaseKeys.FirstOrDefault(kv => kv.Value == phase).Key;

        // ── Keyboard grading mode (round 2 #40) ──────────────────────────────

        private GradeTokenEntry? _tokens;
        private bool _movingByKeyboard;

        private GradeTokenEntry Tokens => _tokens ??= new GradeTokenEntry(ReactionsViewModel.CurrentScale);

        /// <summary>The phase cells in entry order: IS, 37 °C, AHG, the lab's extra phases, CC (as MoveToNextPhase).</summary>
        private static List<string> PhaseOrder()
        {
            var order = new List<string> { "IS", "C37", "AHG" };
            order.AddRange(ExtraPhaseParser.Parse(AppSettings.Current.ExtraPhases));
            order.Add("CC");
            return order;
        }

        private void MoveTo((int Row, string Phase)? target)
        {
            if (target is not var (rowIndex, phase)) return;
            var col = FindColumn(phase);
            if (col == null || rowIndex < 0 || rowIndex >= ReactionsGrid.Items.Count) return;
            _movingByKeyboard = true;
            try
            {
                var item = ReactionsGrid.Items[rowIndex];
                ReactionsGrid.CurrentCell = new DataGridCellInfo(item, col);
                ReactionsGrid.SelectedCells.Clear();
                ReactionsGrid.SelectedCells.Add(ReactionsGrid.CurrentCell);
                ReactionsGrid.ScrollIntoView(item, col);
            }
            finally { _movingByKeyboard = false; }
        }

        private void KeyboardAdvance(ReactionRow row, string phase) =>
            MoveTo(GradeTokenEntry.Next(ReactionsGrid.Items.IndexOf(row), phase, PhaseOrder(), ReactionsGrid.Items.Count));

        private void RecordTypedGrade(ReactionRow row, string phase, string grade)
        {
            row.SetGrade(phase, grade); // one undo step, like a chosen grade
            KeyboardAdvance(row, phase);
        }

        /// <summary>Backspace, Enter, Space and Tab in keyboard grading mode; true when handled.</summary>
        private bool KeyboardGradingKeyDown(Key key, ReactionRow row, string phase)
        {
            switch (key)
            {
                case Key.Back:
                    if (!Tokens.Backspace())
                        MoveTo(GradeTokenEntry.Previous(ReactionsGrid.Items.IndexOf(row), phase, PhaseOrder()));
                    ShowPendingToken();
                    return true;
                case Key.Enter or Key.Space or Key.Tab:
                    var finished = Tokens.Finish();
                    if (finished != null) RecordTypedGrade(row, phase, finished);
                    else if (key != Key.Tab) KeyboardAdvance(row, phase);
                    else return false; // Tab with nothing typed: the grid moves as usual
                    return true;
                default:
                    return false;
            }
        }

        private void ReactionsGrid_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            if (_vm is not { KeyboardGrading: true, GradesReadOnly: false }) return;
            if (ReactionsGrid.CurrentItem is not ReactionRow row || PhaseKey(ReactionsGrid.CurrentColumn) is not string phase) return;
            if (Keyboard.FocusedElement is TextBox or ComboBox { IsDropDownOpen: true }) return;
            foreach (var ch in e.Text)
            {
                if (char.IsWhiteSpace(ch) || char.IsControl(ch)) continue;
                var step = Tokens.Feed(ch);
                switch (step.Outcome)
                {
                    case GradeTokenOutcome.Grade:
                        RecordTypedGrade(row, phase, step.Grade!);
                        if (ReactionsGrid.CurrentItem is ReactionRow next && PhaseKey(ReactionsGrid.CurrentColumn) is string nextPhase)
                            (row, phase) = (next, nextPhase);
                        break;
                    case GradeTokenOutcome.Rejected:
                        _vm.NoteKeyboardGradeRejected(ch, Tokens.Scale);
                        break;
                }
            }
            ShowPendingToken();
            e.Handled = true; // never starts editing the cell as text
        }

        private void ShowPendingToken()
        {
            if (_tokens?.Pending is { Length: > 0 } pending) _vm?.NoteKeyboardGradePending(pending);
        }

        // ── Touch mode grade picker (round 2 #41) ────────────────────────────

        /// <summary>The open grade picker, or null.</summary>
        public System.Windows.Controls.Primitives.Popup? OpenGradePicker { get; private set; }

        /// <summary>In touch mode a tap on a phase cell opens the grade picker instead of the drop-down.</summary>
        private void ReactionsGrid_TouchTap(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || !Accessibility.TouchMode.IsOn(this) || _vm == null || _vm.GradesReadOnly) return;
            if (FindAncestor<DataGridCell>(e.OriginalSource as DependencyObject) is not { } cell) return;
            if (cell.DataContext is not ReactionRow row || PhaseKey(cell.Column) is not string phase) return;
            e.Handled = true;
            ShowGradePicker(cell, row, phase);
        }

        /// <summary>Opens the grade picker under <paramref name="cell"/> for (row, phase).</summary>
        public void ShowGradePicker(UIElement cell, ReactionRow row, string phase)
        {
            CommitGridEdit();
            if (FindColumn(phase) is { } column) ReactionsGrid.CurrentCell = new DataGridCellInfo(row, column);
            if (OpenGradePicker != null) OpenGradePicker.IsOpen = false;
            var popup = GradePicker.Create(cell, ReactionsViewModel.CurrentScale.Grades, g => g, grade =>
            {
                row.SetGrade(phase, grade); // one undo step
                KeyboardAdvance(row, phase);
                ReactionsGrid.Focus();
            });
            popup.Closed += (_, _) => { if (OpenGradePicker == popup) OpenGradePicker = null; };
            OpenGradePicker = popup;
            popup.IsOpen = true;
        }

        private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
        {
            while (d != null && d is not T)
                d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return d as T;
        }

        private void ReactionsGrid_CurrentCellChanged(object? sender, EventArgs e)
        {
            // Moving with the mouse or arrows forgets a half-typed grade.
            if (!_movingByKeyboard) _tokens?.Reset();
        }
    }
}

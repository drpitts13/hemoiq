using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;
using HemoIQ.Views;

namespace HemoIQ.Tests;

/// <summary>
/// A wrong binding path fails silently at run time. The Reactions and Analysis views bind to child
/// view models (<c>Filter.*</c>, <c>Compare.*</c>, <c>Suggestions.*</c>, <c>FinalId.*</c>); these tests
/// show each view off-screen with a seeded database and fail on any binding error that names a
/// HemoIQ view model or row type.
/// </summary>
[Collection("PersistentDatabase")]
public class ViewBindingTests
{
    private static void OnSta(Action body)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new Xunit.Sdk.XunitException(error.ToString());
    }

    private sealed class BindingErrorListener : TraceListener
    {
        private readonly HashSet<string> _typeNames;
        public List<string> Errors { get; } = new();

        public BindingErrorListener()
        {
            _typeNames = typeof(ReactionsViewModel).Assembly.GetTypes()
                .Where(t => t.Namespace == "HemoIQ.ViewModels" && !t.IsNested)
                .Select(t => t.Name.Split('`')[0])
                .ToHashSet(StringComparer.Ordinal);
        }

        public override void Write(string? message) { }

        public override void WriteLine(string? message)
        {
            if (message == null) return;
            lock (Errors)
            {
                if (_typeNames.Any(n => message.Contains($"'{n}'", StringComparison.Ordinal)))
                    Errors.Add(message);
            }
        }
    }

    /// <summary>The views only use the status line and the selected tab of the main view model, so the
    /// tests skip its constructor (which opens the real database).</summary>
    private static MainViewModel DetachedMain() =>
        (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));

    private static void Seed(IsolatedDatabase iso, string accession, bool analyze)
    {
        iso.Db.AddSpecimen(accession, "serum", null);
        var panelId = iso.Db.AddPanel("Bind panel", "L1", "V", 4, null, false);
        iso.Db.LinkSpecimenPanel(accession, panelId);
        var cells = iso.Db.GetPanelCells(panelId);
        foreach (var (cell, value) in cells.Zip(new[] { "+", "+", "-", "-" }))
        {
            iso.Db.UpdatePanelCellAntigen(cell.Id, "E", value);
            iso.Db.UpdatePanelCellAntigen(cell.Id, "K", "+");
            iso.Db.UpdatePanelCellAntigen(cell.Id, "k", "-");
        }
        iso.Db.SaveReaction(accession, panelId, "1", "0", "0", "3+", "NT");
        iso.Db.SaveReaction(accession, panelId, "2", "0", "0", "3+", "NT");
        iso.Db.SaveReaction(accession, panelId, "3", "0", "0", "0", "2+");
        iso.Db.SaveReaction(accession, panelId, "4", "0", "0", "0", "2+");
        if (analyze) iso.Analyzer.AnalyzeSpecimen(accession);
    }

    /// <summary>Builds the view while listening, shows it off-screen, runs <paramref name="exercise"/>, and returns the errors.</summary>
    private static List<string> ShowAndCollectErrors(Func<FrameworkElement> makeView, Action<FrameworkElement>? exercise = null)
    {
        var listener = new BindingErrorListener();
        var source = PresentationTraceSources.DataBindingSource;
        var previousLevel = source.Switch.Level;
        PresentationTraceSources.Refresh();
        source.Listeners.Add(listener);
        source.Switch.Level = SourceLevels.Error;
        Window? window = null;
        try
        {
            var view = makeView();
            window = new Window
            {
                Content = view,
                Width = 1300,
                Height = 900,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000,
                Top = -10000,
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStyle = WindowStyle.None,
            };
            window.Show();
            Flush();
            exercise?.Invoke(view);
            Flush();
        }
        finally
        {
            window?.Close();
            source.Listeners.Remove(listener);
            source.Switch.Level = previousLevel;
        }
        return listener.Errors;
    }

    private static void Flush() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static IEnumerable<T> VisualDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var deeper in VisualDescendants<T>(child)) yield return deeper;
        }
    }

    private static IEnumerable<T> LogicalDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var deeper in LogicalDescendants<T>(child)) yield return deeper;
        }
    }

    [Fact]
    public void Listener_CatchesAWrongPath() => OnSta(() =>
    {
        var errors = ShowAndCollectErrors(() =>
        {
            var text = new TextBlock { DataContext = new SuggestionsPaneViewModel() };
            text.SetBinding(TextBlock.TextProperty, "NoSuchProperty");
            return text;
        });
        Assert.Contains(errors, e => e.Contains("NoSuchProperty", StringComparison.Ordinal));
    });

    [Theory]
    [MemberData(nameof(UiLanguageScope.All), MemberType = typeof(UiLanguageScope))]
    public void ReactionsView_BindsToItsViewModels_WithoutBindingErrors(string language) => OnSta(() =>
    {
        using var uiLanguage = new UiLanguageScope(language);
        using var iso = new IsolatedDatabase();
        Seed(iso, "BIND-R1", analyze: false);
        var vm = new ReactionsViewModel(iso.Db, iso.Analyzer, DetachedMain());
        Assert.Equal("BIND-R1", vm.SelectedSpecimen?.AccessionNumber);
        Assert.Equal(4, vm.Rows.Count);

        ReactionsView? view = null;
        var errors = ShowAndCollectErrors(() => view = new ReactionsView { DataContext = vm }, _ =>
        {
            vm.Compare.CompareMode = true;
            vm.Filter.FilterAntigen = "E";
            vm.Filter.FilterSort = vm.Filter.FilterSortChoices.Last();
        });

        Assert.True(errors.Count == 0, "Binding errors:\n" + string.Join("\n", errors));
        Assert.Equal(2, vm.Filter.VisibleRows.Count);
        var grid = (DataGrid)view!.FindName("ReactionsGrid");
        Assert.Same(vm.Filter.VisibleRows, grid.ItemsSource);
        var compare = (DataGrid)view.FindName("CompareGrid");
        Assert.Same(vm.Compare.CompareRows, compare.ItemsSource);
    });

    [Theory]
    [MemberData(nameof(UiLanguageScope.All), MemberType = typeof(UiLanguageScope))]
    public void AnalysisView_BindsToItsViewModels_OnEveryTab_WithoutBindingErrors(string language) => OnSta(() =>
    {
        using var uiLanguage = new UiLanguageScope(language);
        using var iso = new IsolatedDatabase();
        Seed(iso, "BIND-A1", analyze: true);
        var vm = new AnalysisViewModel(iso.Db, iso.Analyzer, DetachedMain());
        Assert.Equal("BIND-A1", vm.SelectedSpecimen?.AccessionNumber);
        Assert.NotEmpty(vm.RuleoutRows);

        AnalysisView? view = null;
        var errors = ShowAndCollectErrors(() => view = new AnalysisView { DataContext = vm }, v =>
        {
            foreach (var tabs in VisualDescendants<TabControl>(v).ToList())
            {
                for (int i = 0; i < tabs.Items.Count; i++)
                {
                    tabs.SelectedIndex = i;
                    Flush();
                }
            }
            vm.Suggestions.SuggestionsExpanded = !vm.Suggestions.SuggestionsExpanded;
        });

        Assert.True(errors.Count == 0, "Binding errors:\n" + string.Join("\n", errors));
        var finalText = LogicalDescendants<TextBox>(view!)
            .FirstOrDefault(t => t.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == "FinalId.FinalAntibodiesText");
        Assert.NotNull(finalText);
        Assert.Equal(vm.FinalId.FinalAntibodiesText, finalText!.Text);
        // The Heat map tab is filled from the shown result (#27).
        Assert.Equal(4, vm.HeatMap.Rows.Count);
        Assert.NotNull(view!.FindName("HeatMapRows"));
    });

    /// <summary>Round 3 #31: the identification rule row binds, and an override set there is shown after re-analysis.</summary>
    [Theory]
    [MemberData(nameof(UiLanguageScope.All), MemberType = typeof(UiLanguageScope))]
    public void AnalysisView_RuleOverrideRow_BindsAndShowsTheOverride(string language) => OnSta(() =>
    {
        using var uiLanguage = new UiLanguageScope(language);
        using var iso = new IsolatedDatabase();
        Seed(iso, "BIND-O1", analyze: true);
        var labN = HemoIQ.Services.AppSettings.Current.IdentificationCellCount;
        var vm = new AnalysisViewModel(iso.Db, iso.Analyzer, DetachedMain(), iso.Session);
        Assert.True(vm.RuleOverride.HasBanner);
        Assert.False(vm.RuleOverride.IsOverridden);
        Assert.False(vm.RuleOverride.HasSavedOverride);

        AnalysisView? view = null;
        var errors = ShowAndCollectErrors(() => view = new AnalysisView { DataContext = vm }, v =>
        {
            ((Expander)((FrameworkElement)v).FindName("RuleOverrideExpander")).IsExpanded = true;
            Flush();
            // No reason: refused, nothing saved.
            vm.RuleOverride.SelectedCellCount = vm.RuleOverride.CellCountChoices.Single(c => c.Count == 1);
            vm.RuleOverride.ApplyCommand.Execute(null);
            Assert.Null(iso.Db.GetIdentificationRuleOverride("BIND-O1"));
            Assert.NotEmpty(vm.RuleOverride.StatusText);
            // With a reason: saved, and the analysis is out of date until it runs again.
            vm.RuleOverride.Reason = "Only one E- cell available";
            vm.RuleOverride.ApplyCommand.Execute(null);
            Flush();
        });

        Assert.True(errors.Count == 0, "Binding errors:\n" + string.Join("\n", errors));
        Assert.Equal(1, iso.Db.GetIdentificationRuleOverride("BIND-O1")!.CellCount);
        Assert.True(vm.RuleOverride.HasSavedOverride);
        Assert.True(vm.IsStale);
        Assert.Equal(labN, HemoIQ.Services.AppSettings.Current.IdentificationCellCount);
        var cellBox = (ComboBox)view!.FindName("RuleCellCountBox");
        Assert.Same(vm.RuleOverride.CellCountChoices, cellBox.ItemsSource);
        Assert.Equal("1 + 1", ((RuleCellCountChoice)cellBox.SelectedItem).Display);
        Assert.False(string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(cellBox)));

        iso.Analyzer.AnalyzeSpecimen("BIND-O1");
        vm.Refresh();
        vm.RefreshStaleState();
        Assert.False(vm.IsStale);
        Assert.True(vm.RuleOverride.IsOverridden);
        Assert.Contains("1 + 1", vm.RuleOverride.BannerText);
        Assert.Contains("Only one E- cell available", vm.RuleOverride.BannerText);
    });

    [Fact]
    public void AntigramPopOut_LaysOutTheGrid_AndFollowsTheReactionsGrid() => OnSta(() =>
    {
        using var iso = new IsolatedDatabase();
        Seed(iso, "BIND-P1", analyze: false);
        var vm = new ReactionsViewModel(iso.Db, iso.Analyzer, DetachedMain());
        AntigramPopOutView? view = null;
        var errors = ShowAndCollectErrors(() => view = new AntigramPopOutView(vm));

        Assert.True(errors.Count == 0, "Binding errors:\n" + string.Join("\n", errors));
        Assert.Same(vm.Rows, view!.Grid.ItemsSource);
        Assert.True(view.Grid.IsReadOnly);
        var headers = view.Grid.Columns.Select(c => c.Header?.ToString() ?? "").ToList();
        Assert.Contains("Cell", headers);
        Assert.Contains("AHG", headers);
        Assert.True(view.Grid.Columns.Count > 6);
        Assert.Contains("BIND-P1", view.TitleText);
        view.Detach();
    });

    [Fact]
    public void AntigramPopOut_WindowBounds_RoundTrip_AndRefuseNonsense()
    {
        var text = AntigramPopOutWindow.FormatBounds(new Rect(10, 20, 900, 400));
        Assert.True(AntigramPopOutWindow.TryParseBounds(text, out var r));
        Assert.Equal(new Rect(10, 20, 900, 400), r);
        Assert.False(AntigramPopOutWindow.TryParseBounds("1,2,3", out _));
        Assert.False(AntigramPopOutWindow.TryParseBounds("0,0,50,50", out _));
        Assert.False(AntigramPopOutWindow.TryParseBounds("", out _));
    }

    [Theory]
    [MemberData(nameof(UiLanguageScope.All), MemberType = typeof(UiLanguageScope))]
    public void PanelsView_SelectedCellInventory_BindsWithoutErrors(string language) => OnSta(() =>
    {
        using var uiLanguage = new UiLanguageScope(language);
        using var iso = new IsolatedDatabase();
        iso.Db.AddSelectedCell(new HemoIQ.Models.SelectedCellVial
        {
            CellLabel = "Jk null", VialCount = 2,
            Antigens = HemoIQ.Services.SelectedCellInventory.ParseProfile("Jk(a-b-)"),
        });
        var vm = new PanelsViewModel(iso.Db, DetachedMain());
        PanelsView? view = null;
        var errors = ShowAndCollectErrors(() => view = new PanelsView { DataContext = vm }, v =>
        {
            ((Expander)((PanelsView)v).FindName("InventoryExpander")).IsExpanded = true;
            vm.Inventory.Query = "Jk(a-b-)";
        });
        Assert.True(errors.Count == 0, "Binding errors:\n" + string.Join("\n", errors));
        var grid = (DataGrid)view!.FindName("InventoryGrid");
        Assert.Same(vm.Inventory.Items, grid.ItemsSource);
        Assert.Single(vm.Inventory.Items);
    });
}

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;
using HemoIQ.Views.Dialogs;

namespace HemoIQ.Tests;

/// <summary>
/// Accessibility (#41), checked without a screen reader: every view and dialog is laid out off-screen
/// (as ViewBindingTests and DialogHeightGuardTests do) and every focusable button, text box, combo
/// box, check box, radio button, list and grid must have an accessible name, the name a screen reader
/// reads (its automation peer's name: AutomationProperties.Name, a LabeledBy label, or its own text).
/// Every main-menu item has an access key. See docs/ACCESSIBILITY.md.
/// </summary>
[Collection("PersistentDatabase")]
public class AccessibilityGuardTests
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

    private static void Flush() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    /// <summary>Reviewed exceptions: "Owner/ControlType/x:Name-or-index", with the reason.</summary>
    private static readonly Dictionary<string, string> Reviewed = new(StringComparer.Ordinal)
    {
    };

    private static IEnumerable<DependencyObject> VisualDescendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in VisualDescendants(child)) yield return deeper;
        }
    }

    private static bool IsChecked(DependencyObject d) =>
        d is Button or TextBox or ComboBox or CheckBox or RadioButton or DataGrid or ListBox or PasswordBox or DatePicker;

    /// <summary>The name a screen reader reads for the element.</summary>
    internal static string AccessibleName(UIElement element)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(element);
        var name = peer?.GetName();
        if (!string.IsNullOrWhiteSpace(name)) return name;
        // A button whose content is a panel of text: screen readers read the text inside.
        if (element is ContentControl { Content: DependencyObject content })
        {
            var text = string.Join(" ", new[] { content }.Concat(VisualDescendants(content)).OfType<TextBlock>()
                .Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)));
            if (text.Length > 0) return text;
        }
        return "";
    }

    /// <summary>Focusable checked controls with no accessible name, below <paramref name="root"/>.</summary>
    internal static List<string> Unnamed(string owner, DependencyObject root)
    {
        var found = new List<string>();
        foreach (var d in VisualDescendants(root).Where(IsChecked).Cast<FrameworkElement>())
        {
            // Parts of a control's own template (the combo box's text box, the date picker's button, the
            // grid's select-all button) are named by the control itself.
            if (d.TemplatedParent is Control) continue;
            if (!d.Focusable || !d.IsVisible) continue;
            if (AccessibleName(d).Length > 0) continue;
            var id = $"{owner}/{d.GetType().Name}/{(string.IsNullOrEmpty(d.Name) ? Describe(d) : d.Name)}";
            if (!Reviewed.ContainsKey(id)) found.Add(id);
        }
        return found;
    }

    private static string Describe(FrameworkElement d)
    {
        var tip = d.ToolTip as string;
        if (!string.IsNullOrEmpty(tip)) return "tooltip: " + (tip.Length > 50 ? tip[..50] : tip);
        var binding = System.Windows.Data.BindingOperations.GetBindingExpressionBase(d,
            d switch
            {
                TextBox => TextBox.TextProperty,
                ComboBox => Selector.SelectedItemProperty,
                CheckBox => ToggleButton.IsCheckedProperty,
                DataGrid => ItemsControl.ItemsSourceProperty,
                _ => FrameworkElement.TagProperty,
            });
        if (binding is System.Windows.Data.BindingExpression be) return "binding: " + be.ParentBinding.Path?.Path;
        if (d is ButtonBase { Command: not null } b && b.Command is System.Windows.Input.RoutedUICommand rc) return "command: " + rc.Name;
        return "(no name, no binding)";
    }

    private static void ExerciseTabs(FrameworkElement root, Action layout)
    {
        foreach (var tabs in VisualDescendants(root).OfType<TabControl>().ToList())
        {
            for (var i = 0; i < tabs.Items.Count; i++)
            {
                tabs.SelectedIndex = i;
                layout();
            }
        }
    }

    [Theory]
    [MemberData(nameof(UiLanguageScope.All), MemberType = typeof(UiLanguageScope))]
    public void EveryViewControl_HasAnAccessibleName(string language) => OnSta(() =>
    {
        using var uiLanguage = new UiLanguageScope(language);
        var window = new MainWindow();
        var vm = (MainViewModel)window.DataContext;
        var found = new List<string>();
        try
        {
            var tabs = (TabControl)window.FindName("MainTabControl");
            var root = (FrameworkElement)window.Content;
            void Layout()
            {
                root.Measure(new Size(1400, 900));
                root.Arrange(new Rect(0, 0, 1400, 900));
                root.UpdateLayout();
            }
            // IsVisible needs a shown window; lay out and check visibility by layout instead.
            for (var i = 0; i < tabs.Items.Count; i++)
            {
                tabs.SelectedIndex = i;
                Layout();
                var header = ((TabItem)tabs.Items[i]).Header as string ?? i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var content = (FrameworkElement)((TabItem)tabs.Items[i]).Content;
                ExerciseTabs(content, () => { Layout(); found.AddRange(UnnamedLaidOut(header, content)); });
                found.AddRange(UnnamedLaidOut(header, content));
            }
            // The menu bar, Go to box and status bar.
            var chrome = (DockPanel)window.FindName("RootContent");
            foreach (var part in chrome.Children.OfType<FrameworkElement>().Where(c => c != tabs))
                found.AddRange(UnnamedLaidOut("Main window", part));
        }
        finally
        {
            vm.Dispose();
        }
        Assert.True(found.Count == 0,
            "Controls a screen reader cannot name. Add AutomationProperties.Name (or a Label with Target and " +
            "AutomationProperties.LabeledBy), or add a reviewed exception:\n" + string.Join("\n", found.Distinct()));
    });

    /// <summary>As <see cref="Unnamed"/>, for a window that is laid out but not shown (IsVisible is false there).</summary>
    private static List<string> UnnamedLaidOut(string owner, DependencyObject root)
    {
        var found = new List<string>();
        foreach (var d in VisualDescendants(root).Where(IsChecked).Cast<FrameworkElement>())
        {
            if (d.TemplatedParent is Control) continue;
            if (!d.Focusable || d.ActualWidth <= 0 || d.ActualHeight <= 0 || !AncestorsVisible(d)) continue;
            if (AccessibleName(d).Length > 0) continue;
            var id = $"{owner}/{d.GetType().Name}/{(string.IsNullOrEmpty(d.Name) ? Describe(d) : d.Name)}";
            if (!Reviewed.ContainsKey(id)) found.Add(id);
        }
        return found;
    }

    private static bool AncestorsVisible(DependencyObject d)
    {
        for (var e = d; e != null; e = VisualTreeHelper.GetParent(e))
            if (e is UIElement u && u.Visibility != Visibility.Visible) return false;
        return true;
    }

    internal static IEnumerable<(string Name, Func<IsolatedDatabase, Window> Make)> Dialogs() => new (string, Func<IsolatedDatabase, Window>)[]
    {
        ("Specimen", _ => new SpecimenDialog()),
        ("Patient", _ => new PatientDialog("MRN-1", null)),
        ("Panel", _ => new PanelDialog()),
        ("Panel run", _ => new PanelRunDialog()),
        ("Rule", _ => new RuleDialog()),
        ("Reason", _ => new ReasonDialog("Enter the reason for this change.")),
        ("Purge database", iso => new PurgeDatabaseDialog(iso.Db)),
        ("Genotype import", iso => new GenotypeImportDialog(iso.Db, "MRN-1")),
        ("Antigen-negative units", _ => new AntigenNegativeCalculatorDialog("anti-K; anti-E")),
        ("Preferences", _ => new SettingsDialog()),
        ("Roles and permissions", iso => new RolePermissionsDialog(iso.Db)),
        ("De-identified export", iso => new DeidentifiedExportDialog(iso.Db, "S-1")),
        ("De-identified free-text review", iso => new DeidReviewDialog(DeidReviewTests.SampleReview(iso.Db))),
        ("Report template", _ => new ReportTemplateDialog(LabSettings.CreateDefault())),
        ("LIS message log", iso => new LisMessageLogDialog(iso.Db)),
        ("Database connection", iso => new DatabaseConnectionDialog(iso.Db, new HemoIQ.Data.Providers.DatabaseConnectionSettings
        {
            Provider = HemoIQ.Data.Providers.DatabaseProviderKind.SqlServer, Server = "srv",
            Authentication = HemoIQ.Data.Providers.SqlServerAuthentication.SqlLogin,
        })),
        ("Copy to SQL Server", iso => new CopyToSqlServerDialog(iso.Db, new HemoIQ.Data.Providers.DatabaseConnectionSettings())),
        ("Record titer", _ => new TiterDialog("ACC-1", new[] { "anti-D" })),
        ("Prenatal details", _ => new PrenatalDialog("ACC-1", null)),
        ("Clinical workup", iso => new ClinicalWorkupDialog(iso.Db, new Specimen { AccessionNumber = "CW-1", Type = "serum", Mrn = "M-1" }, LabSettings.CreateDefault(), true)),
        ("Grid review", iso => new GridReviewDialog(iso.Db, "CW-1", LabSettings.CreateDefault(), true)),
        ("Start training", _ => new TrainingStartDialog(TrainingCaseLibrary.LoadEmbedded(), "trainee")),
        ("Competency results", _ => new CompetencyResultsDialog(Array.Empty<CompetencyRecord>())),
        ("Compare investigations", iso => new CompareInvestigationsWindow(iso.Db, new Specimen { AccessionNumber = "CMP-1", Mrn = "M-1" })),
        ("Audit log", iso => new AuditLogDialog(iso.Db)),
        ("Users", iso => new UsersDialog(iso.Db)),
        ("Sign in", iso => new SignInDialog(iso.Db)),
        ("Change password", iso => new SignInDialog(iso.Db, SignInDialog.Mode.ChangePassword, "tester")),
        ("Rule sandbox", iso => new RuleSandboxDialog(iso.Db)),
        ("Restore archive", iso => new RestoreArchiveDialog(iso.Db)),
        ("Download from vendor", iso => new DownloadFromVendorDialog(iso.Db)),
        ("Import review", _ => new ImportReviewDialog(new PanelImportReview { Explanation = "Review" })),
        ("Select panel", _ => new SelectPanelDialog(Array.Empty<Models.Panel>())),
        ("Warehouse antigen", _ => new SelectWarehouseAntigenDialog(AntigenConstants.WarehouseCatalog, "Add antigen", "Choose")),
        ("Selected cell", _ => new SelectedCellDialog(new SelectedCellVial())),
        ("Sheet picker", _ => new SheetPickerDialog("file.xlsx", new[] { "Sheet1", "Sheet2" })),
        ("Name prompt", _ => new NamePromptDialog("Save view", "Name:")),
        ("Help", _ => new HelpWindow()),
        ("Lab setup wizard", iso => new LabSetupWizard(iso.Db, new HemoIQ.Services.SettingsProvider())),
    };

    [Theory]
    [MemberData(nameof(UiLanguageScope.All), MemberType = typeof(UiLanguageScope))]
    public void EveryDialogControl_HasAnAccessibleName(string language) => OnSta(() =>
    {
        using var uiLanguage = new UiLanguageScope(language);
        using var iso = new IsolatedDatabase();
        var found = new List<string>();
        foreach (var (name, make) in Dialogs())
        {
            var dlg = make(iso);
            dlg.WindowStartupLocation = WindowStartupLocation.Manual;
            dlg.Left = -10000; dlg.Top = -10000; dlg.ShowInTaskbar = false; dlg.ShowActivated = false;
            dlg.Show();
            try
            {
                dlg.UpdateLayout();
                Flush();
                ExerciseTabs(dlg, () => { dlg.UpdateLayout(); found.AddRange(Unnamed(name, dlg)); });
                found.AddRange(Unnamed(name, dlg));
            }
            finally
            {
                dlg.Close();
            }
        }
        Assert.True(found.Count == 0,
            "Controls a screen reader cannot name. Add AutomationProperties.Name (or a Label with Target and " +
            "AutomationProperties.LabeledBy), or add a reviewed exception:\n" + string.Join("\n", found.Distinct()));
    });

    [Fact]
    public void Guard_FindsAnUnnamedTextBox_AndAcceptsANamedOne() => OnSta(() =>
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBox());
        var named = new TextBox();
        AutomationProperties.SetName(named, "Accession");
        panel.Children.Add(named);
        panel.Children.Add(new Button { Content = "Save" });
        panel.Children.Add(new Button { Content = new StackPanel { Children = { new TextBlock { Text = "Expired" } } } });
        var window = new Window { Content = panel, Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        try
        {
            window.UpdateLayout();
            var found = Unnamed("Test", window);
            Assert.Single(found);
            Assert.StartsWith("Test/TextBox/", found[0]);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Main-menu items without an access key (the underscore letter): none, except reviewed ones.</summary>
    private static readonly HashSet<string> ReviewedMenuItems = new(StringComparer.Ordinal)
    {
        // Help > Topics lists the help topics by title; they are reached with the arrow keys and F1.
    };

    [Theory]
    [MemberData(nameof(UiLanguageScope.All), MemberType = typeof(UiLanguageScope))]
    public void EveryMenuItem_HasAnAccessKey(string language) => OnSta(() =>
    {
        using var uiLanguage = new UiLanguageScope(language);
        var window = new MainWindow();
        var vm = (MainViewModel)window.DataContext;
        try
        {
            var menu = (Menu)window.FindName("MainMenu");
            var topics = (MenuItem)window.FindName("HelpTopicsMenu");
            var missing = new List<string>();
            void Walk(ItemsControl parent, string path)
            {
                foreach (var item in parent.Items.OfType<MenuItem>())
                {
                    var header = item.Header as string ?? "";
                    var itemPath = path + "/" + header;
                    if (!HasAccessKey(header) && !ReviewedMenuItems.Contains(itemPath)) missing.Add(itemPath);
                    if (item != topics) Walk(item, itemPath);
                }
            }
            Walk(menu, "");
            Assert.True(missing.Count == 0, "Menu items without an access key (add _ before a letter):\n" + string.Join("\n", missing));
            var siblings = menu.Items.OfType<MenuItem>().Select(i => AccessKey((string)i.Header)).ToList();
            Assert.Equal(siblings.Count, siblings.Distinct().Count());
        }
        finally
        {
            vm.Dispose();
        }
    });

    internal static bool HasAccessKey(string header)
    {
        var i = header.Replace("__", "", StringComparison.Ordinal).IndexOf('_', StringComparison.Ordinal);
        return i >= 0 && i < header.Length - 1;
    }

    private static char AccessKey(string header) =>
        char.ToUpperInvariant(header[header.Replace("__", "  ", StringComparison.Ordinal).IndexOf('_', StringComparison.Ordinal) + 1]);

    // ── Live regions, keyboard alternatives to double-click, text size ──────────────

    [Fact]
    public void StatusBar_AlertsAndBusyText_AreLiveRegions() => OnSta(() =>
    {
        var window = new MainWindow();
        var vm = (MainViewModel)window.DataContext;
        try
        {
            var bar = VisualOrLogical(window).OfType<StatusBar>().Single();
            var live = LogicalDescendants(bar).OfType<TextBlock>()
                .Where(t => Accessibility.LiveRegion.GetSetting(t) == AutomationLiveSetting.Polite).ToList();
            var bound = live.Select(t => System.Windows.Data.BindingOperations.GetBinding(t, TextBlock.TextProperty)).ToList();
            Assert.Contains(bound, b => b?.Path.Path == "StatusText" && b.NotifyOnTargetUpdated);
            Assert.Contains(bound, b => b?.Path.Path == "AlertText" && b.NotifyOnTargetUpdated);
            Assert.Contains(bound, b => b?.Path.Path == "BusyText" && b.NotifyOnTargetUpdated);
            var status = (TextBlock)window.FindName("StatusTextBlock");
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(status));
            Assert.True(Accessibility.LiveRegion.Announce(status));
        }
        finally
        {
            vm.Dispose();
        }
    });

    private static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in LogicalDescendants(child)) yield return deeper;
        }
    }

    private static IEnumerable<DependencyObject> VisualOrLogical(DependencyObject root) => LogicalDescendants(root);

    [Fact]
    public void Enter_OpensTheSelectedRow_LikeADoubleClick() => OnSta(() =>
    {
        var list = new ListBox { ItemsSource = new[] { "A", "B" } };
        var opened = 0;
        list.MouseDoubleClick += (_, _) => opened++;
        Accessibility.KeyboardActivation.SetEnterOpens(list, true);
        Assert.False(Accessibility.KeyboardActivation.Open(list));
        list.SelectedIndex = 1;
        Assert.True(Accessibility.KeyboardActivation.Open(list));
        Assert.Equal(1, opened);
    });

    /// <summary>Double-click handlers with a keyboard route other than EnterOpens, with the route.</summary>
    private static readonly Dictionary<string, string> ReviewedDoubleClicks = new(StringComparer.Ordinal)
    {
        ["MainWindow.xaml:PaletteList_MouseDoubleClick"] = "Enter in the palette box runs the selected command",
        ["SearchView.xaml:ResultsRow_MouseDoubleClick"] = "ResultsGrid_PreviewKeyDown opens the row on Enter",
        ["WorklistView.xaml:WorklistRow_MouseDoubleClick"] = "WorklistGrid_PreviewKeyDown opens the row on Enter",
        ["SelectWarehouseAntigenDialog.xaml:AntigenList_DoubleClick"] = "multi-select list; Enter presses the default Add button",
    };

    [Fact]
    public void EveryDoubleClickAction_HasAKeyboardRoute()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HemoIQ", "HemoIQ.csproj"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var missing = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(dir!.FullName, "HemoIQ"), "*.xaml", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)) continue;
            var text = File.ReadAllText(file);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text,
                         @"<(?<tag>[\w:.]+)(?<attrs>[^>]*?)(?:MouseDoubleClick=""|Event=""MouseDoubleClick"" Handler="")(?<h>\w+)""(?<rest>[^>]*)>"))
            {
                var id = $"{Path.GetFileName(file)}:{m.Groups["h"].Value}";
                var element = m.Groups["attrs"].Value + m.Groups["rest"].Value;
                if (element.Contains("a11y:KeyboardActivation.EnterOpens=\"True\"", StringComparison.Ordinal)) continue;
                if (!ReviewedDoubleClicks.ContainsKey(id)) missing.Add(id);
            }
        }
        Assert.True(missing.Count == 0,
            "Double-click actions with no keyboard route: add a11y:KeyboardActivation.EnterOpens=\"True\" or review:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void TextSize_At150Percent_ScalesTheWindowText_AndEveryTabLaysOut() => OnSta(() =>
    {
        Assert.Equal(1.0, Accessibility.TextScale.Clamp(0.5));
        Assert.Equal(2.25, Accessibility.TextScale.Clamp(4));
        var window = new MainWindow();
        var vm = (MainViewModel)window.DataContext;
        try
        {
            Accessibility.TextScale.Apply(window.Resources, 1.5);
            Accessibility.TextScale.UseScaledText(window);
            Assert.True(Math.Abs(Accessibility.TextScale.FontSize(1.5) - window.FontSize) < 0.05,
                $"{window.FontSize} source {DependencyPropertyHelper.GetValueSource(window, Window.FontSizeProperty).BaseValueSource} res {window.Resources[Accessibility.TextScale.FontSizeKey]}");
            Assert.True(window.FontSize >= SystemFonts.MessageFontSize * 1.49);
            var tabs = (TabControl)window.FindName("MainTabControl");
            var root = (FrameworkElement)window.Content;
            for (var i = 0; i < tabs.Items.Count; i++)
            {
                tabs.SelectedIndex = i;
                root.Measure(new Size(1280, 800));
                root.Arrange(new Rect(0, 0, 1280, 800));
                root.UpdateLayout();
            }
            var status = (TextBlock)window.FindName("StatusTextBlock");
            Assert.True(status.FontSize >= SystemFonts.StatusFontSize * 1.49, $"status bar text {status.FontSize}");
            var menu = (Menu)window.FindName("MainMenu");
            Assert.True(menu.FontSize >= SystemFonts.MenuFontSize * 1.49, $"menu text {menu.FontSize}");
        }
        finally
        {
            vm.Dispose();
        }
    });
}

using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>
/// UI Automation audit (round 2 #37), the automated half of a screen-reader review: every main tab and
/// every dialog is laid out off-screen and its automation tree (what Narrator and NVDA read, through
/// <see cref="AutomationPeer"/>) is walked. Every keyboard-focusable element must have a name and a
/// specific control type, no item may be read as a .NET type name, no element may set an explicit tab
/// index (the order must come from the layout), and within one panel the Tab order must not jump back up
/// the screen. A person with a screen reader still has to check what this cannot: whether the names make
/// sense, and live announcements (docs/ACCESSIBILITY.md has the manual script).
/// </summary>
[Collection("PersistentDatabase")]
public class AutomationTreeAuditTests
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

    /// <summary>Reviewed findings: "Owner: finding" → why it is acceptable.</summary>
    private static readonly Dictionary<string, string> Reviewed = new(StringComparer.Ordinal)
    {
    };

    /// <summary>Focusable elements checked by the last audits on this thread (a guard that the walk reaches them).</summary>
    [ThreadStatic] private static int Checked;

    /// <summary>Control types that tell a screen-reader user nothing about what a focusable element does.</summary>
    private static readonly AutomationControlType[] Vague =
    {
        AutomationControlType.Custom, AutomationControlType.Pane, AutomationControlType.Group,
    };

    private static bool Shown(UIElement e)
    {
        if (e is FrameworkElement { ActualWidth: <= 0 } or FrameworkElement { ActualHeight: <= 0 }) return false;
        for (DependencyObject? d = e; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : null)
            if (d is UIElement u && u.Visibility != Visibility.Visible) return false;
        return true;
    }

    private static bool LooksLikeTypeName(string name) =>
        name.StartsWith("HemoIQ.", StringComparison.Ordinal) || name.StartsWith("System.", StringComparison.Ordinal) ||
        name.StartsWith("{ ", StringComparison.Ordinal);

    /// <summary>Walks the automation tree below <paramref name="root"/> and returns the findings.</summary>
    internal static List<string> Audit(string owner, UIElement root)
    {
        var findings = new List<string>();
        var peer = UIElementAutomationPeer.CreatePeerForElement(root);
        if (peer == null) return findings;
        var tabStops = new List<FrameworkElement>();
        Walk(owner, peer, findings, tabStops, depth: 0);
        findings.AddRange(FocusOrder(owner, tabStops));
        return findings.Where(f => !Reviewed.ContainsKey(f)).Distinct().ToList();
    }

    private static void Walk(string owner, AutomationPeer peer, List<string> findings, List<FrameworkElement> tabStops, int depth)
    {
        if (depth > 60) return;
        var element = (peer as UIElementAutomationPeer)?.Owner;
        if (element != null && !Shown(element)) return;

        if (peer is ItemAutomationPeer item)
        {
            // Items are read by their text: a data object without one is read as its type name.
            var itemName = peer.GetName() ?? "";
            if (LooksLikeTypeName(itemName))
                findings.Add($"{owner}: item read as a type name '{itemName}' (set DisplayMemberPath or AutomationProperties.Name)");
        }
        else if (element is FrameworkElement fe && fe.Focusable && fe.IsEnabled)
        {
            // Not IsKeyboardFocusable(): it needs a shown window, and the main window is only laid out.
            Checked++;
            var id = Id(fe, peer);
            var name = peer.GetName();
            if (string.IsNullOrWhiteSpace(name) && peer.GetLabeledBy() == null && !NamedByContent(fe))
                findings.Add($"{owner}: {id} has no accessible name");
            else if (name != null && LooksLikeTypeName(name))
                findings.Add($"{owner}: {id} is read as a type name '{name}'");
            if (Vague.Contains(peer.GetAutomationControlType()) && fe.TemplatedParent is not Control && !VagueByDesign(fe))
                findings.Add($"{owner}: {id} is focusable but its control type is {peer.GetAutomationControlType()}");
            if (KeyboardNavigation.GetTabIndex(fe) != int.MaxValue)
                findings.Add($"{owner}: {id} sets an explicit tab index");
            if (fe is not Control c || (c.IsTabStop && KeyboardNavigation.GetIsTabStop(c)))
                tabStops.Add(fe);
        }

        // Rows of data grids are data; their cells are checked by the grid's own peer.
        if (peer is DataGridAutomationPeer) return;
        foreach (var child in peer.GetChildren() ?? new List<AutomationPeer>())
            Walk(owner, child, findings, tabStops, depth + 1);
    }

    /// <summary>
    /// Elements whose UI Automation type is right although it is Pane, Group or Custom: a scroll viewer
    /// (Pane, scrolled with the arrow keys), an expander or group box (Group, with Expand/Collapse), and
    /// WPF's DatePicker, which reports Custom but exposes its value and an Edit and a Button inside.
    /// </summary>
    private static bool VagueByDesign(FrameworkElement fe) =>
        fe is ScrollViewer or FlowDocumentScrollViewer or FlowDocumentReader or Expander or GroupBox or DatePicker;

    private static bool NamedByContent(FrameworkElement fe) =>
        AccessibilityGuardTests.AccessibleName(fe).Length > 0;

    private static string Id(FrameworkElement fe, AutomationPeer peer)
    {
        var name = !string.IsNullOrEmpty(fe.Name) ? fe.Name : peer.GetName();
        if (string.IsNullOrWhiteSpace(name)) name = fe.ToolTip as string ?? "(unnamed)";
        if (name.Length > 40) name = name[..40];
        return $"{peer.GetAutomationControlType()} '{name}'";
    }

    /// <summary>
    /// Tab order: consecutive tab stops with the same parent panel must not go back up the screen
    /// (more than half a row) — Tab follows the element order in XAML, so a field declared before the
    /// one above it is reached first.
    /// </summary>
    private static IEnumerable<string> FocusOrder(string owner, List<FrameworkElement> stops)
    {
        for (var i = 1; i < stops.Count; i++)
        {
            var (a, b) = (stops[i - 1], stops[i]);
            var parent = VisualTreeHelper.GetParent(a);
            if (parent == null || parent != VisualTreeHelper.GetParent(b) || parent is not Panel) continue;
            var aTop = a.TranslatePoint(new Point(), (UIElement)parent).Y;
            var bTop = b.TranslatePoint(new Point(), (UIElement)parent).Y;
            if (bTop < aTop - Math.Max(6, a.ActualHeight / 2))
                yield return $"{owner}: Tab goes back up from {Describe(a)} to {Describe(b)}";
        }
    }

    private static string Describe(FrameworkElement fe)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(fe);
        return peer == null ? fe.GetType().Name : Id(fe, peer);
    }

    private sealed class Opaque { }

    [Fact]
    public void Audit_FindsUnnamedControls_TypeNames_TabIndexes_AndBackwardTabOrder() => OnSta(() =>
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(60) });
        var lower = new TextBox { Name = "Lower" };
        System.Windows.Automation.AutomationProperties.SetName(lower, "Lower");
        Grid.SetRow(lower, 1);
        var upper = new TextBox(); // declared after the lower one, and unnamed
        KeyboardNavigation.SetTabIndex(upper, 3);
        var list = new ListBox { ItemsSource = new[] { new Opaque() } };
        System.Windows.Automation.AutomationProperties.SetName(list, "Things");
        Grid.SetRow(list, 2);
        grid.Children.Add(lower);
        grid.Children.Add(upper);
        grid.Children.Add(list);
        var probe = new UserControl { Content = grid };
        probe.Measure(new Size(400, 200));
        probe.Arrange(new Rect(0, 0, 400, 200));
        probe.UpdateLayout();

        var findings = Audit("Probe", probe);
        Assert.Contains(findings, f => f.Contains("has no accessible name", StringComparison.Ordinal));
        Assert.Contains(findings, f => f.Contains("explicit tab index", StringComparison.Ordinal));
        Assert.Contains(findings, f => f.Contains("Tab goes back up from Edit 'Lower'", StringComparison.Ordinal));
        Assert.Contains(findings, f => f.Contains("type name", StringComparison.Ordinal));
    });

    [Theory]
    [MemberData(nameof(UiLanguageScope.All), MemberType = typeof(UiLanguageScope))]
    public void MainTabs_AutomationTree_NamesTypesAndFocusOrder(string language) => OnSta(() =>
    {
        using var uiLanguage = new UiLanguageScope(language);
        // Never shown: the Loaded handler's start-up prompts are modal. Laid out instead.
        var window = new MainWindow();
        var vm = (MainViewModel)window.DataContext;
        var findings = new List<string>();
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
            for (var i = 0; i < tabs.Items.Count; i++)
            {
                tabs.SelectedIndex = i;
                Layout();
                var item = (TabItem)tabs.Items[i];
                var header = item.Header as string ?? "tab " + i;
                var content = (FrameworkElement)item.Content;
                foreach (var inner in AccessibilityGuardTestsAccess.TabControls(content))
                    for (var j = 0; j < inner.Items.Count; j++)
                    {
                        inner.SelectedIndex = j;
                        Layout();
                        findings.AddRange(Audit($"{header}/{(inner.Items[j] as TabItem)?.Header ?? j}", content));
                    }
                findings.AddRange(Audit(header, content));
            }
            var chrome = (DockPanel)window.FindName("RootContent");
            foreach (var part in chrome.Children.OfType<FrameworkElement>().Where(c => c != tabs))
                findings.AddRange(Audit("Main window", part));
        }
        finally
        {
            vm.Dispose();
        }
        Assert.True(Checked > 300, $"Only {Checked} focusable elements were reached");
        Assert.True(findings.Count == 0, "Automation tree findings:\n" + string.Join("\n", findings.Distinct()));
    });

    [Theory]
    [MemberData(nameof(UiLanguageScope.All), MemberType = typeof(UiLanguageScope))]
    public void Dialogs_AutomationTree_NamesTypesAndFocusOrder(string language) => OnSta(() =>
    {
        using var uiLanguage = new UiLanguageScope(language);
        using var iso = new IsolatedDatabase();
        var findings = new List<string>();
        foreach (var (name, make) in AccessibilityGuardTests.Dialogs())
        {
            var dlg = make(iso);
            dlg.WindowStartupLocation = WindowStartupLocation.Manual;
            dlg.Left = -10000; dlg.Top = -10000; dlg.ShowInTaskbar = false; dlg.ShowActivated = false;
            dlg.Show();
            try
            {
                dlg.UpdateLayout();
                Flush();
                var content = (UIElement)dlg.Content;
                foreach (var inner in AccessibilityGuardTestsAccess.TabControls((FrameworkElement)content))
                    for (var j = 0; j < inner.Items.Count; j++)
                    {
                        inner.SelectedIndex = j;
                        dlg.UpdateLayout();
                        findings.AddRange(Audit($"{name}/{(inner.Items[j] as TabItem)?.Header ?? j}", dlg));
                    }
                findings.AddRange(Audit(name, dlg));
            }
            finally
            {
                dlg.Close();
            }
        }
        Assert.True(Checked > 200, $"Only {Checked} focusable elements were reached");
        Assert.True(findings.Count == 0, "Automation tree findings:\n" + string.Join("\n", findings.Distinct()));
    });
}

internal static class AccessibilityGuardTestsAccess
{
    public static List<TabControl> TabControls(DependencyObject root)
    {
        var found = new List<TabControl>();
        void Walk(DependencyObject d)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var child = VisualTreeHelper.GetChild(d, i);
                if (child is TabControl t) found.Add(t);
                Walk(child);
            }
        }
        Walk(root);
        return found;
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>
/// Translated text is longer than English (Spanish by about a fifth, pseudo-localization by a third):
/// a caption in a fixed-width button, label or column must not be cut off (round 2 #35). Every
/// dialog and every main tab is laid out in English, Spanish and pseudo-localization; a one-line
/// text whose layout slot, or an ancestor's, is narrower than the text is reported. Text in grids,
/// combo boxes, text boxes and scrolled regions, and text that trims itself with an ellipsis, is
/// not checked: there the user can widen, scroll or hover.
/// </summary>
[Collection("PersistentDatabase")]
public class TextClippingGuardTests
{
    private const double Tolerance = 2;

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

    private static IEnumerable<DependencyObject> VisualDescendants(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in VisualDescendants(child)) yield return d;
        }
    }

    private static bool Laid(UIElement e)
    {
        for (DependencyObject? d = e; d != null; d = VisualTreeHelper.GetParent(d))
            if (d is UIElement u && u.Visibility != Visibility.Visible) return false;
        return e.RenderSize.Width > 0 && e.RenderSize.Height > 0;
    }

    /// <summary>Containers where a long text is acceptable: the user can scroll, widen or open them.</summary>
    private static bool Exempt(DependencyObject d) =>
        d is DataGrid or DataGridCell or DataGridColumnHeader or ComboBox or TextBoxBase or ScrollContentPresenter
            or ListBox or TreeView or Popup or ToolTip or StatusBar or ToolBar or TabPanel;

    private static IEnumerable<DependencyObject> Ancestors(DependencyObject d, DependencyObject root)
    {
        for (var e = d; e != null && e != root; e = VisualTreeHelper.GetParent(e))
            yield return e;
    }

    /// <summary>What fixes the width: an element's Width or a Grid column's absolute width.</summary>
    private static string Constraint(DependencyObject text, DependencyObject root)
    {
        foreach (var d in Ancestors(text, root))
        {
            if (d is not FrameworkElement fe) continue;
            if (!double.IsNaN(fe.Width)) return $"Width={fe.Width} on {fe.GetType().Name} {fe.Name}".TrimEnd();
            if (!double.IsInfinity(fe.MaxWidth)) return $"MaxWidth={fe.MaxWidth} on {fe.GetType().Name} {fe.Name}".TrimEnd();
            if (VisualTreeHelper.GetParent(fe) is Grid grid && grid.ColumnDefinitions.Count > 0 && Grid.GetColumnSpan(fe) == 1)
            {
                var column = grid.ColumnDefinitions[Math.Min(Grid.GetColumn(fe), grid.ColumnDefinitions.Count - 1)];
                if (column.Width.IsAbsolute) return $"Grid column {Grid.GetColumn(fe)} Width={column.Width.Value} ({grid.Name})";
                if (column.Width.IsStar) return $"Grid star column {Grid.GetColumn(fe)} ({grid.Name})";
            }
        }
        return "no fixed width found";
    }

    /// <summary>One-line texts in <paramref name="root"/> that do not fit their layout slot.</summary>
    internal static List<string> Clipped(string owner, FrameworkElement root)
    {
        var found = new List<string>();
        foreach (var text in VisualDescendants(root).OfType<TextBlock>())
        {
            if (string.IsNullOrWhiteSpace(text.Text) || !Laid(text)) continue;
            if (text.TextWrapping != TextWrapping.NoWrap || text.TextTrimming != TextTrimming.None) continue;
            if (Ancestors(text, root).Any(Exempt) || text.TemplatedParent is TextBoxBase or DatePicker) continue;
            var width = text.RenderSize.Width;
            foreach (var d in Ancestors(text, root))
            {
                if (d is not FrameworkElement fe) continue;
                var clip = LayoutInformation.GetLayoutClip(fe);
                if (clip == null || clip.Bounds.IsEmpty) continue;
                Rect bounds;
                try { bounds = text.TransformToAncestor(fe).TransformBounds(new Rect(0, 0, width, text.RenderSize.Height)); }
                catch (InvalidOperationException) { break; }
                if (width > clip.Bounds.Width + Tolerance && (bounds.Right > clip.Bounds.Right + Tolerance || bounds.Left < clip.Bounds.Left - Tolerance))
                {
                    found.Add($"{owner}: \"{text.Text}\" ({width:0} px) is cut off ({clip.Bounds.Width:0} px); {Constraint(text, root)}");
                    break;
                }
            }
        }
        return found;
    }

    private static void ExerciseTabs(FrameworkElement root, Action check)
    {
        check();
        foreach (var tabs in VisualDescendants(root).OfType<TabControl>().ToList())
            for (var i = 0; i < tabs.Items.Count; i++)
            {
                tabs.SelectedIndex = i;
                check();
            }
    }

    [Theory]
    [MemberData(nameof(UiLanguageScope.All), MemberType = typeof(UiLanguageScope))]
    public void Dialogs_DoNotCutOffTranslatedText(string language) => OnSta(() =>
    {
        using var uiLanguage = new UiLanguageScope(language);
        using var iso = new IsolatedDatabase();
        var found = new List<string>();
        foreach (var (name, make) in AccessibilityGuardTests.Dialogs())
        {
            var dlg = make(iso);
            dlg.WindowStartupLocation = WindowStartupLocation.Manual;
            dlg.Left = -10000; dlg.Top = -10000; dlg.ShowInTaskbar = false; dlg.ShowActivated = false;
            dlg.Show();
            try
            {
                ExerciseTabs(dlg, () => { dlg.UpdateLayout(); Flush(); found.AddRange(Clipped(name, dlg)); });
            }
            finally
            {
                dlg.Close();
            }
        }
        Assert.True(found.Count == 0,
            $"Text cut off in {language}. Let the control size to its content (MinWidth instead of Width, " +
            "Auto columns) or let the text wrap:\n" + string.Join("\n", found.Distinct()));
    });

    [Theory]
    [MemberData(nameof(UiLanguageScope.All), MemberType = typeof(UiLanguageScope))]
    public void MainTabs_DoNotCutOffTranslatedText(string language) => OnSta(() =>
    {
        using var uiLanguage = new UiLanguageScope(language);
        var window = new MainWindow();
        var vm = (MainViewModel)window.DataContext;
        var found = new List<string>();
        try
        {
            var tabs = (TabControl)window.FindName("MainTabControl");
            var root = (FrameworkElement)window.Content;
            for (var i = 0; i < tabs.Items.Count; i++)
            {
                tabs.SelectedIndex = i;
                var content = (FrameworkElement)((TabItem)tabs.Items[i]).Content;
                ExerciseTabs(content, () =>
                {
                    root.Measure(new Size(1400, 900));
                    root.Arrange(new Rect(0, 0, 1400, 900));
                    root.UpdateLayout();
                    found.AddRange(Clipped($"tab {i}", content));
                });
            }
        }
        finally
        {
            vm.Dispose();
        }
        Assert.True(found.Count == 0,
            $"Text cut off in {language}. Let the control size to its content (MinWidth instead of Width, " +
            "Auto columns) or let the text wrap:\n" + string.Join("\n", found.Distinct()));
    });

    [Fact]
    public void Guard_FindsTextCutOffByAFixedWidthButton() => OnSta(() =>
    {
        var panel = new StackPanel();
        panel.Children.Add(new Button { Width = 40, Content = "A very long caption that cannot fit" });
        panel.Children.Add(new Button { Content = "Fits" });
        var window = new Window { Content = panel, Width = 400, Height = 200, Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        try
        {
            window.UpdateLayout();
            var found = Clipped("Test", window);
            Assert.Single(found);
            Assert.Contains("A very long caption", found[0]);
        }
        finally
        {
            window.Close();
        }
    });
}

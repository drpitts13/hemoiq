using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using HemoIQ.Accessibility;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.Themes;
using HemoIQ.ViewModels;
using HemoIQ.Views;

namespace HemoIQ.Tests;

/// <summary>Touch mode (round 2 #41): 44-pixel hit targets on any theme, larger grid cells, grade picker on tap.</summary>
[Collection("PersistentDatabase")]
public class TouchModeTests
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

    [Fact]
    public void Setting_IsOffByDefault_AndNotTransferred()
    {
        Assert.False(LabSettings.CreateDefault().TouchMode);
        var json = PreferenceTransfer.Export(new LabSettings { TouchMode = true }, new DateTime(2026, 12, 1));
        Assert.DoesNotContain("touch", json, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(ThemeManager.Light)]
    [InlineData(ThemeManager.Dark)]
    [InlineData(ThemeManager.HighContrast)]
    public void LayersOnEveryTheme_KeepingItsStyles_AndComesOffAgain(string theme) => OnSta(() =>
    {
        var resources = new ResourceDictionary();
        ThemeManager.Apply(resources, theme);
        var themeButton = resources[typeof(Button)] as Style;
        TouchMode.Apply(resources, true);
        Assert.True(TouchMode.IsOn(resources));
        var touchButton = (Style)resources[typeof(Button)];
        Assert.Same(themeButton, touchButton.BasedOn);
        Assert.Contains(touchButton.Setters.OfType<Setter>(), s => s.Property == FrameworkElement.MinHeightProperty && (double)s.Value! >= 44);

        // A button, a check box and a grid row laid out under touch mode are at least 44 px high.
        var button = new Button { Content = "OK" };
        var check = new CheckBox { Content = "Hide" };
        var grid = new DataGrid { ItemsSource = new[] { new { A = "x" } }, RowHeight = 28 };
        var root = new StackPanel { Resources = resources, Children = { button, check, grid } };
        root.Measure(new Size(800, 600));
        root.Arrange(new Rect(0, 0, 800, 600));
        root.UpdateLayout();
        Assert.True(button.ActualHeight >= TouchMode.MinTarget, $"button {button.ActualHeight}");
        Assert.True(button.ActualWidth >= TouchMode.MinTarget, $"button width {button.ActualWidth}");
        Assert.True(check.ActualHeight >= TouchMode.MinTarget, $"check box {check.ActualHeight}");
        Assert.Equal(TouchMode.MinTarget, grid.MinRowHeight);
        Assert.True(TouchMode.IsOn(button));

        // Switching the theme and re-applying keeps one touch dictionary, last, on the new theme.
        ThemeManager.Apply(resources, theme == ThemeManager.Dark ? ThemeManager.Light : ThemeManager.Dark);
        TouchMode.Apply(resources, true);
        Assert.Single(resources.MergedDictionaries, d => d.Contains(TouchMode.MarkerKey));
        Assert.True(resources.MergedDictionaries[^1].Contains(TouchMode.MarkerKey));

        TouchMode.Apply(resources, false);
        Assert.False(TouchMode.IsOn(resources));
        Assert.Same(resources.MergedDictionaries[0][typeof(Button)] as Style, resources[typeof(Button)] as Style);
    });

    [Fact]
    public void GradePicker_OffersTheScale_InLargeNamedButtons() => OnSta(() =>
    {
        var chosen = new List<string>();
        var popup = GradePicker.Create(new Border(), new[] { "0", "1+", "NT" }, g => g, chosen.Add);
        var buttons = FindAll<Button>(popup.Child).ToList();
        Assert.Equal(4, buttons.Count); // three grades and Cancel
        Assert.All(buttons, b =>
        {
            Assert.True(b.MinHeight >= TouchMode.MinTarget && b.Width >= TouchMode.MinTarget);
            Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(b)));
        });
        popup.IsOpen = true;
        buttons[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal(new[] { "1+" }, chosen);
        Assert.False(popup.IsOpen);
        popup.IsOpen = true;
        buttons[^1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Single(chosen);
        Assert.False(popup.IsOpen);
    });

    [Fact]
    public void TappingAPhaseCell_InTouchMode_OpensThePicker_AndRecordsTheGrade() => OnSta(() =>
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("TOUCH-1", "serum", null);
        var panelId = iso.Db.AddPanel("Touch panel", "T1", "V", 2, null, false);
        iso.Db.LinkSpecimenPanel("TOUCH-1", panelId);
        var vm = new ReactionsViewModel(iso.Db, iso.Analyzer,
            (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel)));
        var view = new ReactionsView { DataContext = vm };
        var resources = new ResourceDictionary();
        ThemeManager.Apply(resources, ThemeManager.Dark);
        TouchMode.Apply(resources, true);
        var window = new Window
        {
            Content = view, Resources = resources, Width = 1300, Height = 900,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000,
            ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None,
        };
        try
        {
            window.Show();
            Flush();
            var grid = (DataGrid)view.FindName("ReactionsGrid");
            var rowElement = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(0);
            Assert.True(rowElement.ActualHeight >= TouchMode.MinTarget, $"row {rowElement.ActualHeight}");

            var ahg = grid.Columns.First(c => view.PhaseOf(c) == "AHG");
            var cell = (DataGridCell)ahg.GetCellContent(rowElement)!.Parent;
            var tap = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
            { RoutedEvent = UIElement.PreviewMouseDownEvent };
            Assert.True(TouchMode.IsOn(view), "touch on for the view");
            Assert.False(vm.GradesReadOnly);
            Assert.IsType<ReactionRow>(cell.DataContext);
            cell.RaiseEvent(tap);
            Assert.True(tap.Handled, "tap handled");
            var picker = view.OpenGradePicker;
            Assert.NotNull(picker);
            var threePlus = FindAll<Button>(picker!.Child).First(b => (string)b.Content == "3+");
            threePlus.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal("3+", vm.Rows[0].GetGrade("AHG"));
            Assert.Equal("CC", view.PhaseOf(grid.CurrentCell.Column)); // moved on
            vm.Undo();
            Assert.NotEqual("3+", vm.Rows[0].GetGrade("AHG"));

            // Touch mode off: the tap is left to the grid.
            TouchMode.Apply(resources, false);
            var plain = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
            { RoutedEvent = UIElement.PreviewMouseDownEvent };
            cell.RaiseEvent(plain);
            Assert.False(plain.Handled);
        }
        finally
        {
            window.Close();
        }
    });

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T t) yield return t;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var found in FindAll<T>(child))
                yield return found;
    }
}

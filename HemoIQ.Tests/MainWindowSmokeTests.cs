using System.Windows;
using System.Windows.Controls;
using HemoIQ.Services;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>
/// Builds the real main window (every tab's view, the Go to box, the status-bar alert and the lock
/// screen) so a XAML mistake that only shows at run time fails a test. The database is the test
/// data root's, never the user's.
/// </summary>
[Collection("PersistentDatabase")]
public class MainWindowSmokeTests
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

    [Fact]
    public void MainWindow_Loads_WithGoToAlertAndLockScreen()
    {
        OnSta(() =>
        {
            // Never shown: showing would run the window's Loaded handler, whose first-run prompts
            // (intended use, draft recovery) are modal and would block the test host.
            var window = new MainWindow();
            var vm = (MainViewModel)window.DataContext;
            try
            {
                // Lay out each tab in turn so every view's XAML is parsed and bound.
                var tabs = (TabControl)window.FindName("MainTabControl");
                var root = (FrameworkElement)window.Content;
                for (var i = 0; i < tabs.Items.Count; i++)
                {
                    tabs.SelectedIndex = i;
                    root.Measure(new Size(1280, 800));
                    root.Arrange(new Rect(0, 0, 1280, 800));
                    root.UpdateLayout();
                    Assert.NotNull(((TabItem)tabs.Items[i]).Content);
                }

                Assert.NotNull(window.FindName("GoToBox"));
                Assert.Equal(Visibility.Collapsed, ((FrameworkElement)window.FindName("LockOverlay")).Visibility);
                Assert.NotNull(vm.GoToCommand);
                Assert.NotNull(vm.ShowConsistencyReportCommand);

                var missing = vm.GoTo("NO-SUCH-LABEL");
                Assert.Equal(BarcodeTargetKind.None, missing.Kind);
                Assert.Contains("no specimen, panel lot or MRN matches", vm.StatusText);
            }
            finally
            {
                vm.Dispose(); // no Close(): its Closing handler asks to confirm quitting
            }
        });
    }
}

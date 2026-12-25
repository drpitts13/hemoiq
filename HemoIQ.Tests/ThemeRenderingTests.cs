using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HemoIQ.Themes;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>
/// Lays out every tab of the real main window in each theme (#31), so a broken control template or a
/// missing brush fails here. Set HEMOIQ_THEME_SNAPSHOTS to a folder to also save a PNG of each tab.
/// </summary>
[Collection("PersistentDatabase")]
public class ThemeRenderingTests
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

    [Theory]
    [InlineData(ThemeManager.Light)]
    [InlineData(ThemeManager.Dark)]
    [InlineData(ThemeManager.HighContrast)]
    [InlineData(ThemeManager.SystemHighContrast)]
    public void MainWindow_LaysOutEveryTab_InTheTheme(string theme) => OnSta(() =>
    {
        // Never shown: the Loaded handler's first-run prompts are modal (see MainWindowSmokeTests).
        var window = new MainWindow();
        var vm = (MainViewModel)window.DataContext;
        try
        {
            ThemeManager.Apply(window.Resources, theme);
            ThemeManager.UseThemeColours(window);
            var snapshots = Environment.GetEnvironmentVariable("HEMOIQ_THEME_SNAPSHOTS");
            var tabs = (TabControl)window.FindName("MainTabControl");
            var root = (FrameworkElement)window.Content;
            for (var i = 0; i < tabs.Items.Count; i++)
            {
                tabs.SelectedIndex = i;
                root.Measure(new Size(1280, 800));
                root.Arrange(new Rect(0, 0, 1280, 800));
                root.UpdateLayout();
                if (!string.IsNullOrEmpty(snapshots))
                {
                    var host = new Border { Background = window.Background, Child = null };
                    var bitmap = new RenderTargetBitmap(1280, 800, 96, 96, PixelFormats.Pbgra32);
                    var bg = new DrawingVisual();
                    using (var dc = bg.RenderOpen()) dc.DrawRectangle(window.Background, null, new Rect(0, 0, 1280, 800));
                    bitmap.Render(bg);
                    bitmap.Render(root);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    Directory.CreateDirectory(snapshots);
                    using var file = File.Create(Path.Combine(snapshots, $"{theme}-{i}.png"));
                    encoder.Save(file);
                    Assert.NotNull(host);
                }
            }
            Assert.Equal(theme, ThemeManager.Current(window.Resources));
        }
        finally
        {
            vm.Dispose();
        }
    });
}

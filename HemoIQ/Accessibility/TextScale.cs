using System.Windows;
using Microsoft.Win32;

namespace HemoIQ.Accessibility
{
    /// <summary>
    /// Follows the Windows "Text size" setting (Settings &gt; Accessibility &gt; Text size, 100–225 %), which WPF
    /// does not apply by itself (#41). Every window's base font size points at the <see cref="FontSizeKey"/>
    /// resource; the application sets it to the Windows message font size times the text-size factor, at
    /// start-up and when the setting changes. Text with a fixed FontSize in XAML (headings, count cards)
    /// does not change; see docs/ACCESSIBILITY.md.
    /// </summary>
    public static class TextScale
    {
        public const string FontSizeKey = "UiFontSize";
        public const double MaxFactor = 2.25;

        /// <summary>The Windows text-size factor: 1.0 (100 %) to 2.25; 1.0 when not set.</summary>
        public static double WindowsFactor()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
                return key?.GetValue("TextScaleFactor") is int percent ? Clamp(percent / 100.0) : 1.0;
            }
            catch (System.Security.SecurityException) { return 1.0; }
            catch (System.UnauthorizedAccessException) { return 1.0; }
        }

        public static double Clamp(double factor) =>
            double.IsNaN(factor) || factor < 1.0 ? 1.0 : factor > MaxFactor ? MaxFactor : factor;

        /// <summary>The base font size for a text-size factor.</summary>
        public static double FontSize(double factor) => System.Math.Round(SystemFonts.MessageFontSize * Clamp(factor), 1);

        /// <summary>Sets the base font size in <paramref name="resources"/> (the application's, or one window's).</summary>
        public static void Apply(ResourceDictionary resources, double factor)
        {
            var size = FontSize(factor);
            resources[FontSizeKey] = size;
            // Menus, the status bar, tool tips and context menus take their size from these system keys.
            resources[SystemFonts.MessageFontSizeKey] = size;
            resources[SystemFonts.MenuFontSizeKey] = System.Math.Round(SystemFonts.MenuFontSize * Clamp(factor), 1);
            resources[SystemFonts.StatusFontSizeKey] = System.Math.Round(SystemFonts.StatusFontSize * Clamp(factor), 1);
        }

        public static void RegisterWindowDefaults() =>
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) => { if (sender is Window w) UseScaledText(w); }));

        /// <summary>Points the window's font size at <see cref="FontSizeKey"/>, unless it sets its own.</summary>
        public static void UseScaledText(Window window)
        {
            if (DependencyPropertyHelper.GetValueSource(window, Window.FontSizeProperty).BaseValueSource <= BaseValueSource.DefaultStyle)
                window.SetResourceReference(Window.FontSizeProperty, FontSizeKey);
        }
    }
}

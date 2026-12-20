using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// Shows an edit dialog for viewing only, when another workstation has the record open for
    /// editing: every field is read-only, Save is hidden, Cancel becomes Close, and a notice at the
    /// top says who is editing it.
    /// </summary>
    public static class ReadOnlyDialog
    {
        public static void Apply(Window window, string notice)
        {
            foreach (var element in Descendants(window))
            {
                switch (element)
                {
                    case TextBox box:
                        box.IsReadOnly = true;
                        break;
                    case Button button when button.IsCancel:
                        button.Content = "Close";
                        break;
                    case Button button when button.IsDefault:
                        button.Visibility = Visibility.Collapsed;
                        break;
                    case Button button when IsHelp(button):
                        break;
                    case ButtonBase or ComboBox or Selector or DatePicker or RangeBase:
                        ((UIElement)element).IsEnabled = false;
                        break;
                }
            }

            window.Title += " (read-only)";
            var content = window.Content as UIElement;
            window.Content = null;
            var dock = new DockPanel { LastChildFill = true };
            var banner = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xCE)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xC8, 0x9B, 0x00)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(12, 8, 12, 8),
                Child = new TextBlock { Text = notice, TextWrapping = TextWrapping.Wrap },
            };
            AutomationName(banner, notice);
            DockPanel.SetDock(banner, Dock.Top);
            dock.Children.Add(banner);
            if (content != null) dock.Children.Add(content);
            window.Content = dock;
        }

        private static void AutomationName(DependencyObject element, string name) =>
            System.Windows.Automation.AutomationProperties.SetName(element, name);

        private static bool IsHelp(Button button) =>
            button.Content is string text && text.Replace("_", "").Trim() == "Help";

        private static System.Collections.Generic.IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            {
                yield return child;
                foreach (var d in Descendants(child)) yield return d;
            }
        }
    }
}

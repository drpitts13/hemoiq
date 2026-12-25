using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace HemoIQ.Accessibility
{
    /// <summary>
    /// Keyboard access for lists and grids that open their selected row on a double-click (#41):
    /// with <c>a11y:KeyboardActivation.EnterOpens="True"</c>, pressing Enter on the selected row
    /// raises the same MouseDoubleClick handler, so no action is mouse-only.
    /// </summary>
    public static class KeyboardActivation
    {
        public static readonly DependencyProperty EnterOpensProperty = DependencyProperty.RegisterAttached(
            "EnterOpens", typeof(bool), typeof(KeyboardActivation), new PropertyMetadata(false, OnChanged));

        public static bool GetEnterOpens(DependencyObject d) => (bool)d.GetValue(EnterOpensProperty);

        public static void SetEnterOpens(DependencyObject d, bool value) => d.SetValue(EnterOpensProperty, value);

        private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not Selector selector) return;
            selector.PreviewKeyDown -= OnPreviewKeyDown;
            if ((bool)e.NewValue) selector.PreviewKeyDown += OnPreviewKeyDown;
        }

        private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key is not (Key.Enter or Key.Return) || Keyboard.Modifiers != ModifierKeys.None) return;
            if (sender is not Selector selector || selector.SelectedItem == null) return;
            // A cell being edited keeps Enter.
            if (e.OriginalSource is TextBoxBase or ComboBox) return;
            if (selector is DataGrid { IsReadOnly: false }) return;
            e.Handled = Open(selector);
        }

        /// <summary>Raises the selector's MouseDoubleClick handlers for its selected item.</summary>
        public static bool Open(Selector selector)
        {
            if (selector.SelectedItem == null) return false;
            selector.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, System.Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = Control.MouseDoubleClickEvent,
                Source = selector,
            });
            return true;
        }
    }
}

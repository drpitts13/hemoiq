using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace HemoIQ.Accessibility
{
    /// <summary>
    /// Touch mode (round 2 #41): a resource dictionary merged last into the application's resources that
    /// makes every button, box, check box, tab, menu item, list and grid row at least
    /// <see cref="MinTarget"/> pixels high (and buttons that wide), widens scroll bars, and tells the
    /// Reactions grid to open a grade picker when a phase cell is tapped. Its styles are based on the
    /// styles of the theme underneath, so it layers on Light, Dark and High contrast alike; it is rebuilt
    /// whenever the theme changes. Per workstation, like the theme; not transferred.
    /// </summary>
    public static class TouchMode
    {
        /// <summary>The minimum hit target, in device-independent pixels (WCAG 2.5.5 / Windows touch guidance).</summary>
        public const double MinTarget = 44;
        /// <summary>Scroll bar width in touch mode.</summary>
        public const double ScrollBarSize = 24;
        /// <summary>Marks the merged touch dictionary (its value is true).</summary>
        public const string MarkerKey = "TouchModeOn";

        private static readonly Type[] Targets =
        {
            typeof(Button), typeof(ToggleButton), typeof(RepeatButton), typeof(CheckBox), typeof(RadioButton),
            typeof(ComboBox), typeof(ComboBoxItem), typeof(TextBox), typeof(PasswordBox), typeof(DatePicker),
            typeof(MenuItem), typeof(TabItem), typeof(ListBoxItem), typeof(ListViewItem), typeof(TreeViewItem),
            typeof(DataGridRow), typeof(DataGridColumnHeader), typeof(Expander),
        };

        /// <summary>Whether <paramref name="resources"/> holds the touch dictionary.</summary>
        public static bool IsOn(ResourceDictionary resources) => resources.MergedDictionaries.Any(IsTouch);

        /// <summary>Whether touch mode is on for <paramref name="element"/> (through its resources or the application's).</summary>
        public static bool IsOn(FrameworkElement element) => element.TryFindResource(MarkerKey) is true;

        private static bool IsTouch(ResourceDictionary d) => d.Contains(MarkerKey);

        /// <summary>Adds (on) or removes (off) the touch dictionary; rebuilt on the current theme each call.</summary>
        public static void Apply(ResourceDictionary resources, bool on)
        {
            foreach (var old in resources.MergedDictionaries.Where(IsTouch).ToList())
                resources.MergedDictionaries.Remove(old);
            if (on) resources.MergedDictionaries.Add(Build(resources));
        }

        /// <summary>The touch dictionary for the styles now in <paramref name="resources"/> (without a touch dictionary).</summary>
        public static ResourceDictionary Build(ResourceDictionary resources)
        {
            var touch = new ResourceDictionary { [MarkerKey] = true };
            foreach (var type in Targets)
            {
                var style = new Style(type, resources[type] as Style);
                style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, MinTarget));
                if (typeof(ButtonBase).IsAssignableFrom(type) && type != typeof(CheckBox) && type != typeof(RadioButton))
                    style.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, MinTarget));
                if (type == typeof(CheckBox) || type == typeof(RadioButton))
                    style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
                touch[type] = style;
            }
            var grid = new Style(typeof(DataGrid), resources[typeof(DataGrid)] as Style);
            grid.Setters.Add(new Setter(DataGrid.MinRowHeightProperty, MinTarget));
            grid.Setters.Add(new Setter(DataGrid.MinColumnWidthProperty, MinTarget));
            touch[typeof(DataGrid)] = grid;
            touch[SystemParameters.VerticalScrollBarWidthKey] = ScrollBarSize;
            touch[SystemParameters.HorizontalScrollBarHeightKey] = ScrollBarSize;
            touch[SystemParameters.VerticalScrollBarButtonHeightKey] = ScrollBarSize;
            touch[SystemParameters.HorizontalScrollBarButtonWidthKey] = ScrollBarSize;
            return touch;
        }
    }
}

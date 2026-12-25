using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace HemoIQ.Themes
{
    /// <summary>
    /// Theme brushes chosen by a binding: <c>theme:ThemeBrush.Background="{Binding BackgroundKey}"</c> points
    /// the element's Background at the theme brush with that key (a dynamic resource reference, so it
    /// follows a theme switch). Used where a view model decides the meaning, for example the heat map role.
    /// </summary>
    public static class ThemeBrush
    {
        public static readonly DependencyProperty BackgroundProperty = DependencyProperty.RegisterAttached(
            "Background", typeof(string), typeof(ThemeBrush), new PropertyMetadata(null, OnBackgroundChanged));

        public static string? GetBackground(DependencyObject d) => (string?)d.GetValue(BackgroundProperty);
        public static void SetBackground(DependencyObject d, string? value) => d.SetValue(BackgroundProperty, value);

        private static void OnBackgroundChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var property = d switch
            {
                Border => Border.BackgroundProperty,
                Control => Control.BackgroundProperty,
                Panel => Panel.BackgroundProperty,
                TextBlock => TextBlock.BackgroundProperty,
                TextElement => TextElement.BackgroundProperty,
                _ => null,
            };
            if (property == null) return;
            if (e.NewValue is string key && key.Length > 0)
            {
                if (d is FrameworkElement fe) fe.SetResourceReference(property, key);
                else if (d is FrameworkContentElement fce) fce.SetResourceReference(property, key);
            }
            else
            {
                d.ClearValue(property);
            }
        }

        /// <summary>A setter value that follows the theme (for styles built in code).</summary>
        public static DynamicResourceExtension Ref(string key) => new(key);
    }
}

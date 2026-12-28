using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace HemoIQ.Views
{
    /// <summary>
    /// The grade picker of touch mode (round 2 #41): a pop-up of large buttons, one per grade on the lab's
    /// scale, opened by tapping a phase cell on the Reactions grid. Choosing a grade records it like the
    /// cell's drop-down (one undo step) and moves to the next cell; Cancel or a tap outside closes it.
    /// </summary>
    public static class GradePicker
    {
        public const double ButtonWidth = 64;

        public static Popup Create(UIElement placementTarget, IEnumerable<string> grades, Func<string, string> label, Action<string> chosen)
        {
            var popup = new Popup
            {
                PlacementTarget = placementTarget,
                Placement = PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = false,
            };
            var buttons = new WrapPanel { MaxWidth = ButtonWidth * 5 + 20 };
            foreach (var grade in grades)
            {
                var g = grade;
                var button = MakeButton(label(g), "Grade " + label(g));
                button.Click += (_, _) =>
                {
                    popup.IsOpen = false;
                    chosen(g);
                };
                buttons.Children.Add(button);
            }
            var cancel = MakeButton(Resources.Strings.GradePicker_Cancel, Resources.Strings.GradePicker_Cancel);
            cancel.IsCancel = true;
            cancel.Click += (_, _) => popup.IsOpen = false;
            buttons.Children.Add(cancel);

            var title = new TextBlock { Text = Resources.Strings.GradePicker_Title, Margin = new Thickness(4, 2, 4, 4), FontWeight = FontWeights.SemiBold };
            title.SetResourceReference(TextBlock.ForegroundProperty, "ControlText");
            var panel = new StackPanel { Children = { title, buttons } };
            var border = new Border { Child = panel, Padding = new Thickness(6), BorderThickness = new Thickness(1) };
            border.SetResourceReference(Border.BackgroundProperty, "PopupBackground");
            border.SetResourceReference(Border.BorderBrushProperty, "ControlBorder");
            AutomationProperties.SetName(border, Resources.Strings.GradePicker_Title);
            border.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape) return;
                popup.IsOpen = false;
                e.Handled = true;
            };
            popup.Child = border;
            popup.Opened += (_, _) => buttons.Children.OfType<Button>().FirstOrDefault()?.Focus();
            return popup;
        }

        private static Button MakeButton(string content, string name)
        {
            var button = new Button
            {
                Content = content,
                Width = ButtonWidth,
                MinHeight = Accessibility.TouchMode.MinTarget,
                Margin = new Thickness(2),
                FontSize = 16,
            };
            AutomationProperties.SetName(button, name);
            return button;
        }
    }
}

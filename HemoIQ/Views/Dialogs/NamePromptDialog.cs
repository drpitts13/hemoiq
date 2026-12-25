using System.Windows;
using System.Windows.Controls;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>Asks for a short name (a saved search or Worklist view). Built in code.</summary>
    public sealed class NamePromptDialog : Window
    {
        private readonly TextBox _box;

        public string EnteredName => _box.Text.Trim();

        public NamePromptDialog(string title, string prompt, string initial = "", int maxLength = 60)
        {
            Title = title;
            Width = 380;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var root = new StackPanel { Margin = new Thickness(12) };
            root.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            _box = new TextBox { Text = initial, MaxLength = maxLength };
            System.Windows.Automation.AutomationProperties.SetName(_box, prompt);
            root.Children.Add(_box);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var ok = new Button { Content = "Save", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 6, 0) };
            ok.Click += (_, _) =>
            {
                if (EnteredName.Length == 0) { _box.Focus(); return; }
                DialogResult = true;
            };
            buttons.Children.Add(ok);
            buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 });
            root.Children.Add(buttons);
            Content = root;
            Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); };
        }

        /// <summary>Shows the prompt over the main window; null when cancelled.</summary>
        public static string? Ask(string title, string prompt, string initial = "")
        {
            var dlg = new NamePromptDialog(title, prompt, initial) { Owner = Application.Current?.MainWindow };
            return dlg.ShowDialog() == true ? dlg.EnteredName : null;
        }
    }
}

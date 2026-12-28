using HemoIQ.Resources;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// Asks which worksheet of a workbook to import when more than one reads as an antigram
    /// (one lot per sheet). Built in code: a list and OK / Cancel.
    /// </summary>
    public sealed class SheetPickerDialog : Window
    {
        private readonly ListBox _list;

        public string? SelectedSheet => _list.SelectedItem as string;

        public SheetPickerDialog(string fileName, IReadOnlyList<string> sheets)
        {
            Title = Strings.SheetPickerDialog_Msg_ChooseWorksheet;
            Width = 420;
            SizeToContent = SizeToContent.Height;
            MaxHeight = 600;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var root = new StackPanel { Margin = new Thickness(12) };
            root.Children.Add(new TextBlock
            {
                Text = Strings.Format(nameof(Strings.SheetPickerDialog_Msg_HasWorksheetsReadAntigram), fileName, sheets.Count) +
                       Strings.SheetPickerDialog_Msg_ImportOneNowImportFileAgain,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8),
            });
            _list = new ListBox { ItemsSource = sheets, SelectedIndex = 0, MaxHeight = 400, MinHeight = 80 };
            System.Windows.Automation.AutomationProperties.SetName(_list, "Worksheets");
            _list.MouseDoubleClick += (_, _) => Accept();
            _list.KeyDown += (_, e) => { if (e.Key == Key.Enter) Accept(); };
            root.Children.Add(_list);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0),
            };
            var ok = new Button { Content = "Import", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 6, 0) };
            ok.Click += (_, _) => Accept();
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            root.Children.Add(buttons);
            Content = root;
            Loaded += (_, _) => _list.Focus();
        }

        private void Accept()
        {
            if (SelectedSheet == null) return;
            DialogResult = true;
        }
    }
}

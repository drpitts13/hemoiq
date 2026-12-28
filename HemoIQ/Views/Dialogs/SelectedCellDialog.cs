using HemoIQ.Resources;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// Add or edit one selected cell in the inventory: label, antigen profile (typed as text, e.g. "Jk(a-b-) K- Fy(a+b-)"),
    /// special types, source, lot, expiry, vials, location and notes. The database validates and audits the save.
    /// </summary>
    public sealed class SelectedCellDialog : Window
    {
        private readonly SelectedCellVial _vial;
        private readonly TextBox _label = new(), _profile = new(), _special = new(), _source = new(), _lot = new(),
            _expires = new(), _vials = new(), _location = new(), _notes = new();
        private readonly TextBlock _parsed = new() { TextWrapping = TextWrapping.Wrap };

        public SelectedCellDialog(SelectedCellVial vial)
        {
            _vial = vial;
            _parsed.SetResourceReference(TextBlock.ForegroundProperty, "DimText");
            Title = vial.Id == 0 ? Strings.SelectedCellDialog_Msg_AddSelectedCell : Strings.Format(nameof(Strings.SelectedCellDialog_Msg_EditSelectedCell), vial.CellLabel);
            Width = 520;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            HemoIQ.Help.Help.SetTopic(this, "panels");

            var grid = new Grid { Margin = new Thickness(12) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 110 });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var row = 0;
            void Add(string caption, FrameworkElement field, string? tip = null)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var l = new TextBlock { Text = caption, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 6, 3) };
                Grid.SetRow(l, row);
                Grid.SetRow(field, row);
                Grid.SetColumn(field, 1);
                field.Margin = new Thickness(0, 3, 0, 3);
                if (tip != null) field.ToolTip = tip;
                // Screen readers read the caption as the field's name (#41).
                if (caption.Length > 0) System.Windows.Automation.AutomationProperties.SetName(field, caption.TrimEnd(':'));
                grid.Children.Add(l);
                grid.Children.Add(field);
                row++;
            }

            _label.Text = vial.CellLabel;
            _profile.Text = vial.ProfileDisplay;
            _special.Text = vial.SpecialTypes ?? "";
            _source.Text = vial.Source ?? "";
            _lot.Text = vial.LotNumber ?? "";
            _expires.Text = vial.ExpirationDate ?? "";
            _vials.Text = vial.VialCount.ToString(CultureInfo.InvariantCulture);
            _location.Text = vial.Location ?? "";
            _notes.Text = vial.Notes ?? "";
            _profile.TextChanged += (_, _) => ShowParsed();

            Add(Strings.SelectedCellDialog_Msg_CellLabel, _label, Strings.SelectedCellDialog_Msg_NameVialEGJkB);
            Add(Strings.SelectedCellDialog_Msg_AntigenProfile, _profile, Strings.SelectedCellDialog_Msg_TypedAntigensEGJkB);
            Add("", _parsed);
            Add(Strings.SelectedCellDialog_Msg_SpecialTypes, _special, Strings.SelectedCellDialog_Msg_RareAntigensNotesRecommenderReadsE);
            Add("Source:", _source, Strings.SelectedCellDialog_Msg_SupplierReferenceLab);
            Add("Lot:", _lot);
            Add("Expires:", _expires, Strings.SelectedCellDialog_Msg_YyyyMMDdExpiredVialsNot);
            Add("Vials:", _vials, Strings.SelectedCellDialog_Msg_VialsHand0999);
            Add("Location:", _location, Strings.SelectedCellDialog_Msg_FreezerRackBoxPosition);
            Add("Notes:", _notes);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var ok = new Button { Content = "Save", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
            ok.Click += (_, _) => Accept();
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            Add("", buttons);
            Content = grid;
            ShowParsed();
        }

        /// <summary>The edited vial when saved, else null.</summary>
        public SelectedCellVial? Result { get; private set; }

        private void ShowParsed()
        {
            var parsed = SelectedCellInventory.ParseProfile(_profile.Text);
            _parsed.Text = parsed.Count == 0
                ? Strings.SelectedCellDialog_Msg_NoAntigensReadYet
                : Strings.SelectedCellDialog_Msg_Read + new SelectedCellVial { Antigens = parsed }.ProfileDisplay;
        }

        private void Accept()
        {
            if (!int.TryParse(_vials.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var vials))
            {
                MessageBox.Show(this, Strings.SelectedCellDialog_Msg_VialsMustWholeNumber, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _vial.CellLabel = _label.Text.Trim();
            _vial.Antigens = SelectedCellInventory.ParseProfile(_profile.Text);
            _vial.SpecialTypes = _special.Text.Trim();
            _vial.Source = _source.Text.Trim();
            _vial.LotNumber = _lot.Text.Trim();
            _vial.ExpirationDate = _expires.Text.Trim();
            _vial.VialCount = vials;
            _vial.Location = _location.Text.Trim();
            _vial.Notes = _notes.Text.Trim();
            Result = _vial;
            DialogResult = true;
        }
    }
}

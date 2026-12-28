using HemoIQ.Resources;
using System;
using System.Windows;
using System.Windows.Controls;
using ModelPanel = HemoIQ.Models.Panel;

namespace HemoIQ.Views.Dialogs
{
    public partial class PanelDialog : Window
    {
        public string PanelName => NameBox.Text.Trim();
        public string? LotNumber => string.IsNullOrWhiteSpace(LotBox.Text) ? null : LotBox.Text.Trim();
        public string? Vendor => string.IsNullOrWhiteSpace(VendorBox.Text) ? null : VendorBox.Text.Trim();
        public int NumCells => int.TryParse(NumCellsBox.Text, out var n) ? n : 16;
        public int StartCell => int.TryParse(StartCellBox.Text, out var s) ? s : 1;
        public string? ExpirationDate => ExpirationPicker.SelectedDate?.ToString("yyyy-MM-dd");
        public bool IncludeAc => IncludeAcCheck.IsChecked == true;
        public bool ItemIsActive => ActiveCheck.IsChecked == true;
        public string? CatalogNumber => string.IsNullOrWhiteSpace(CatalogBox.Text) ? null : CatalogBox.Text.Trim();
        public string? ProductLine => string.IsNullOrWhiteSpace(ProductLineBox.Text) ? null : ProductLineBox.Text.Trim();
        public bool EnzymeTreated => EnzymeCheck.IsChecked == true;

        public PanelDialog(ModelPanel? existing = null)
        {
            InitializeComponent();
            if (existing != null)
            {
                Title = Strings.PanelDialog_Msg_EditPanel;
                NameBox.Text = existing.Name;
                LotBox.Text = existing.LotNumber;
                VendorBox.Text = existing.Vendor;
                NumCellsBox.Text = existing.NumCells.ToString();
                StartCellBox.Text = existing.StartCell.ToString();
                IncludeAcCheck.IsChecked = existing.IncludeAc;
                CatalogBox.Text = existing.CatalogNumber;
                ProductLineBox.Text = existing.ProductLine;
                EnzymeCheck.IsChecked = existing.EnzymeTreated;
                if (existing.ExpirationDate != null &&
                    DateTime.TryParse(existing.ExpirationDate, out var d))
                    ExpirationPicker.SelectedDate = d;
                ActiveCheck.IsChecked = existing.IsActive;
                if (existing.HasImportArtifact)
                {
                    ArtifactHint.Visibility = Visibility.Visible;
                    ArtifactHint.Text = string.IsNullOrWhiteSpace(existing.SourceSha256)
                        ? Strings.PanelDialog_Msg_ImportArtifactPathStoredUseArtifact
                        : Strings.PanelDialog_Msg_ImportSHA256 + existing.SourceSha256 + Strings.PanelDialog_Msg_UseArtifactPanelsTabOpenVerify;
                }
            }
            else
            {
                ActiveCheck.IsChecked = true;
            }
        }

        /// <summary>The last barcode cross-check shown in this dialog, or null.</summary>
        public HemoIQ.Services.Barcodes.PanelBarcodeFindings? BarcodeFindings { get; private set; }

        // async void: a WPF event handler. Decoding a large scan takes a moment, so it runs in the background.
        private async void ReadBarcodeClick(object sender, RoutedEventArgs e)
        {
            var open = new Microsoft.Win32.OpenFileDialog
            {
                Title = Strings.PanelDialog_Msg_ReadBarcodesAntigramSheetPanelBox,
                Filter = "Images and PDF|*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp;*.gif;*.pdf|All files|*.*",
            };
            if (open.ShowDialog(this) != true) return;
            BarcodeButton.IsEnabled = false;
            BarcodeText.Visibility = Visibility.Visible;
            BarcodeText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "DimText");
            BarcodeText.Text = Strings.PanelDialog_Msg_ReadingBarcodes;
            try
            {
                var file = open.FileName;
                var read = await System.Threading.Tasks.Task.Run(() => HemoIQ.Services.Barcodes.BarcodeImageReader.ReadFile(file));
                ApplyBarcodes(read);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                BarcodeText.Text = Strings.PanelDialog_Msg_FileCouldNotRead + ex.Message;
            }
            finally
            {
                BarcodeButton.IsEnabled = true;
            }
        }

        /// <summary>
        /// Cross-checks decoded barcodes with the lot and expiry in the dialog: fills a blank field,
        /// flags a different value in red and keeps what was typed.
        /// </summary>
        public void ApplyBarcodes(HemoIQ.Services.Barcodes.BarcodeReadResult read)
        {
            var findings = HemoIQ.Services.Barcodes.PanelBarcodeCheck.Compare(read, LotNumber, ExpirationDate);
            if (findings.PrefillLot != null) LotBox.Text = findings.PrefillLot;
            if (findings.PrefillExpiry != null &&
                DateTime.TryParseExact(findings.PrefillExpiry, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var expiry))
                ExpirationPicker.SelectedDate = expiry;
            BarcodeFindings = findings;
            BarcodeText.Visibility = Visibility.Visible;
            BarcodeText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty,
                findings.HasMismatch ? "ErrorText" : "SubtleText");
            BarcodeText.FontWeight = findings.HasMismatch ? FontWeights.SemiBold : FontWeights.Normal;
            var summary = findings.Summary();
            BarcodeText.Text = summary.Length == 0 ? Strings.PanelDialog_Msg_NoBarcodeWasFound : summary;
        }

        private void ExpirationPicker_SelectedDateChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ExpirationPicker.SelectedDate.HasValue &&
                ExpirationPicker.SelectedDate.Value.Date < DateTime.Today)
            {
                ActiveCheck.IsChecked = false;
            }
        }

        private void SaveClick(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(NameBox.Text))
            {
                MessageBox.Show(Strings.PanelDialog_Msg_PanelNameRequired, Strings.PanelDialog_Msg_Validation,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                NameBox.Focus();
                return;
            }
            if (!int.TryParse(NumCellsBox.Text, out var n) || n < 1 || n > 100)
            {
                MessageBox.Show(Strings.PanelDialog_Msg_NumberCellsMustBetween1100, Strings.PanelDialog_Msg_Validation,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                NumCellsBox.Focus();
                return;
            }
            if (!int.TryParse(StartCellBox.Text, out var s) || s < 1)
            {
                MessageBox.Show(Strings.PanelDialog_Msg_StartingCellNumberMust1Greater, Strings.PanelDialog_Msg_Validation,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                StartCellBox.Focus();
                return;
            }
            DialogResult = true;
        }
    }
}

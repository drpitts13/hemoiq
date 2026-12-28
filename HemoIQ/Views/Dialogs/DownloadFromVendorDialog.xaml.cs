using HemoIQ.Resources;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Services.Vendors;
using Microsoft.Win32;

namespace HemoIQ.Views.Dialogs
{
    public partial class DownloadFromVendorDialog : Window
    {
        private readonly DatabaseService _db;
        private readonly VendorCatalogService _catalog;
        private readonly VendorPanelImportService _importer;
        private readonly DialogBusy _busy;

        public int? ImportedPanelId { get; private set; }
        public string? ImportedPanelName { get; private set; }

        public DownloadFromVendorDialog(DatabaseService db)
        {
            InitializeComponent();
            _db = db;
            _catalog = new VendorCatalogService();
            _importer = new VendorPanelImportService(db);
            _busy = new DialogBusy(this);
            VendorBox.ItemsSource = _catalog.Sources.Select(s => s.DisplayName).ToList();
            VendorBox.SelectedIndex = 0;
            Closed += (_, _) => _catalog.Dispose();
        }

        private IVendorPanelSource? SelectedSource
        {
            get
            {
                if (VendorBox.SelectedItem is not string name) return null;
                return _catalog.Sources.FirstOrDefault(s => s.DisplayName == name);
            }
        }

        private void VendorBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            LotGrid.ItemsSource = null;
            var source = SelectedSource;
            if (source == null) return;
            HintText.Text = source.ListLotsUnavailableReason ?? "";
            RefreshButton.IsEnabled = source.CanListLots;
            ImportSelectedButton.IsEnabled = source.CanListLots;
            StatusText.Text = source.CanListLots
                ? Strings.DownloadFromVendorDialog_Msg_ClickRefreshLotsLoadPublicCatalog
                : source.ListLotsUnavailableReason;
        }

        private async void RefreshClick(object sender, RoutedEventArgs e)
        {
            var source = SelectedSource;
            if (source == null || !source.CanListLots) return;
            RefreshButton.IsEnabled = false;
            StatusText.Text = Strings.DownloadFromVendorDialog_Msg_LoadingPublicLotCatalog;
            try
            {
                var lots = await source.ListLotsAsync().ConfigureAwait(true);
                LotGrid.ItemsSource = lots;
                StatusText.Text = lots.Count == 0
                    ? Strings.DownloadFromVendorDialog_Msg_NoPublicLotsWereListedImport
                    : Strings.Format(nameof(Strings.DownloadFromVendorDialog_Msg_FoundPublicLotSSelectOne), lots.Count);
            }
            catch (Exception ex)
            {
                StatusText.Text = Strings.DownloadFromVendorDialog_Msg_CouldNotListLots + ex.Message;
            }
            finally
            {
                RefreshButton.IsEnabled = true;
            }
        }

        private async void ImportSelectedClick(object sender, RoutedEventArgs e)
        {
            if (LotGrid.SelectedItem is not VendorLotListing lot)
            {
                MessageBox.Show(Strings.DownloadFromVendorDialog_Msg_SelectLotCatalog, Strings.DownloadFromVendorDialog_Msg_Download,
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (string.IsNullOrWhiteSpace(lot.DownloadUrl))
            {
                MessageBox.Show(Strings.DownloadFromVendorDialog_Msg_ListingHasNoPublicDownloadURL,
                    Strings.DownloadFromVendorDialog_Msg_Download, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ImportSelectedButton.IsEnabled = false;
            StatusText.Text = Strings.Format(nameof(Strings.DownloadFromVendorDialog_Msg_Downloading), lot.LotNumber);
            try
            {
                var parsed = await _catalog.DownloadAndParseAsync(lot).ConfigureAwait(true);
                await PersistParsedAsync(parsed);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, Strings.DownloadFromVendorDialog_Msg_Download, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                ImportSelectedButton.IsEnabled = true;
            }
        }

        // async void: a WPF event handler. Parsing (a PDF can take seconds) and saving run in the background.
        private async void ImportFileClick(object sender, RoutedEventArgs e)
        {
            var source = SelectedSource;
            if (source == null || _busy.IsBusy) return;
            var open = new OpenFileDialog
            {
                Title = Strings.DownloadFromVendorDialog_Msg_ImportVendorPanelFile,
                Filter = "Vendor files|*.pdf;*.csv;*.json;*.xml;*.xlsx|PDF|*.pdf|CSV|*.csv|JSON|*.json|XML|*.xml|Excel|*.xlsx|All files|*.*"
            };
            if (open.ShowDialog() != true) return;
            try
            {
                var (vendorId, file) = (source.VendorId, open.FileName);
                var parsed = await _busy.RunAsync(Strings.DownloadFromVendorDialog_Msg_ReadingFile, () => _catalog.ImportFile(vendorId, file));
                parsed.SourceUrl ??= open.FileName;
                Services.Barcodes.PanelBarcodeFindings? barcodes = null;
                if (Services.Barcodes.BarcodeImageReader.CanRead(file))
                {
                    var read = await _busy.RunAsync(Strings.DownloadFromVendorDialog_Msg_ReadingBarcodes, () => Services.Barcodes.BarcodeImageReader.ReadFile(file));
                    barcodes = Services.Barcodes.PanelBarcodeCheck.Compare(read, parsed.LotNumber, parsed.ExpirationDate);
                    if (!parsed.Success)
                    {
                        // A barcode-only sheet (no antigen table): say what the barcodes carry, for manual entry.
                        MessageBox.Show(Strings.DownloadFromVendorDialog_Msg_CouldNotParseVendorFile + string.Join("\n", parsed.Errors.Take(12)) +
                            (read.Barcodes.Count == 0 ? "" : Strings.DownloadFromVendorDialog_Msg_SheetSBarcodesSay + barcodes.Summary() +
                             Strings.DownloadFromVendorDialog_Msg_EnterAntigramPanelsTabUseRead),
                            Strings.DownloadFromVendorDialog_Msg_Import, MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    // Fill only what the sheet text left blank; a disagreement is shown, never resolved here.
                    parsed.LotNumber ??= barcodes.PrefillLot;
                    parsed.ExpirationDate ??= barcodes.PrefillExpiry;
                    if (barcodes.HasMismatch &&
                        MessageBox.Show(barcodes.Summary() + Strings.DownloadFromVendorDialog_Msg_ImportLotAnywayStoredInactiveReview,
                            Strings.DownloadFromVendorDialog_Msg_BarcodeMismatch, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                        return;
                }
                await PersistParsedAsync(parsed, barcodes);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, Strings.DownloadFromVendorDialog_Msg_Import, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async Task PersistParsedAsync(VendorParseResult parsed, Services.Barcodes.PanelBarcodeFindings? barcodes = null)
        {
            if (!parsed.Success)
            {
                MessageBox.Show(
                    Strings.DownloadFromVendorDialog_Msg_CouldNotParseVendorFile + string.Join("\n", parsed.Errors.Take(12)),
                    Strings.DownloadFromVendorDialog_Msg_Import, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var existing = _db.FindPanelByVendorLot(parsed.Vendor, parsed.LotNumber);
            var replace = false;
            if (existing != null)
            {
                var answer = MessageBox.Show(
                    Strings.Format(nameof(Strings.DownloadFromVendorDialog_Msg_LotAlreadyStoredReplace), parsed.LotNumber, parsed.Vendor, existing.Name),
                    Strings.DownloadFromVendorDialog_Msg_DuplicateLot, MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes) return;
                replace = true;
            }

            var outcome = await _busy.RunAsync(Strings.DownloadFromVendorDialog_Msg_SavingPanel, () => _importer.Import(parsed, replace));
            ImportedPanelId = outcome.PanelId;
            ImportedPanelName = parsed.Name;
            if (barcodes?.Summary() is { Length: > 0 } barcodeText)
                outcome.Review.Explanation = barcodeText + Environment.NewLine + Environment.NewLine + outcome.Review.Explanation;
            var reviewDlg = new ImportReviewDialog(outcome.Review) { Owner = this };
            if (reviewDlg.ShowDialog() == true && reviewDlg.ActivateRequested)
                _db.SetPanelActive(outcome.PanelId, true, Services.PanelActivationCoverage.Check(_db, _db.GetPanel(outcome.PanelId)!));
            StatusText.Text = Strings.Format(nameof(Strings.DownloadFromVendorDialog_Msg_ImportedCells), parsed.Name, parsed.Cells.Count, outcome.Review.Explanation);
            DialogResult = true;
        }
    }
}

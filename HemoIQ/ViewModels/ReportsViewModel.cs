using HemoIQ.Resources;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.ViewModels
{
    public class ReportsViewModel : BaseViewModel
    {
        private readonly DatabaseService _db;
        private readonly ReportService _reportService;
        private readonly MainViewModel? _main;
        private readonly Services.Lis.LisExportService? _lis;

        public ObservableCollection<Specimen> Specimens { get; } = new();
        public ObservableCollection<Panel> Panels { get; } = new();

        public ObservableCollection<string> ReportTypes { get; } = new()
        {
            "Specimen Summary",
            "Panel Summary",
            "Analysis Results",
            "All Specimens",
            "All Panels",
            "Clinical Identification",
            "Panel Antigram",
            "Pending Work",
            "Bench Worksheet"
        };

        private string _selectedReportType = "All Specimens";
        public string SelectedReportType
        {
            get => _selectedReportType;
            set
            {
                var changed = SetField(ref _selectedReportType, value);
                UpdatePreview();
                if (changed && _main?.SelectedTabIndex == 5)
                    AnnounceStatus();
            }
        }

        private Specimen? _selectedSpecimen;
        public Specimen? SelectedSpecimen
        {
            get => _selectedSpecimen;
            set { SetField(ref _selectedSpecimen, value); UpdatePreview(); }
        }

        private Panel? _selectedPanel;
        public Panel? SelectedPanel
        {
            get => _selectedPanel;
            set { SetField(ref _selectedPanel, value); UpdatePreview(); }
        }

        private string _previewText = string.Empty;
        public string PreviewText
        {
            get => _previewText;
            set
            {
                if (SetField(ref _previewText, value))
                {
                    (CopyCommand as RelayCommand)?.RaiseCanExecuteChanged();
                    (PrintCommand as RelayCommand)?.RaiseCanExecuteChanged();
                }
            }
        }

        private string _specimenFilter = string.Empty;
        public string SpecimenFilter
        {
            get => _specimenFilter;
            set { if (SetField(ref _specimenFilter, value)) ApplySpecimenFilter(); }
        }

        public bool NeedsSpecimen => SelectedReportType is
            "Specimen Summary" or "Analysis Results" or "Clinical Identification" or "Bench Worksheet";

        public bool NeedsPanel => SelectedReportType is "Panel Summary" or "Panel Antigram";

        private string _recipient = string.Empty;
        /// <summary>
        /// Optional: who this copy is going to (person, location, method). Recorded on the
        /// report_output audit entry so an amended report can list whom to notify.
        /// </summary>
        public string Recipient
        {
            get => _recipient;
            set => SetField(ref _recipient, value ?? string.Empty);
        }

        private string? RecipientOrNull => string.IsNullOrWhiteSpace(Recipient) ? null : Recipient;

        public ICommand ExportCsvCommand { get; }
        public ICommand ExportPdfCommand { get; }
        public ICommand CopyCommand { get; }
        public ICommand PrintCommand { get; }
        /// <summary>Writes the selected specimen's final identification to the LIS outbound folder (HL7 ORU^R01).</summary>
        public ICommand SendToLisCommand { get; }

        /// <summary>Send to LIS is shown for specimen reports when LIS export is configured.</summary>
        public bool ShowSendToLis => NeedsSpecimen && _lis?.IsEnabled == true;

        private List<Specimen> _allSpecimens = new();
        private List<Panel> _allPanels = new();

        /// <param name="reports">The report service; a new one over <paramref name="db"/> when null.</param>
        /// <param name="lis">The LIS export; Send to LIS is hidden when null.</param>
        public ReportsViewModel(DatabaseService db, MainViewModel? main = null, ReportService? reports = null,
            Services.Lis.LisExportService? lis = null)
        {
            _db = db;
            _main = main;
            _lis = lis;
            _reportService = reports ?? new ReportService(db);

            ExportCsvCommand = new AsyncRelayCommand(ExportCsvAsync, () => IsNotBusy);
            ExportPdfCommand = new AsyncRelayCommand(ExportPdfAsync, () => IsNotBusy);
            CopyCommand = new RelayCommand(CopyPreview, () => IsNotBusy && CanSharePreview(PreviewText));
            PrintCommand = new RelayCommand(PrintPreview, () => IsNotBusy && CanSharePreview(PreviewText));
            SendToLisCommand = new AsyncRelayCommand(SendToLisAsync,
                () => IsNotBusy && _lis != null && _lis.HasSomethingToSend(SelectedSpecimen));

            _allSpecimens = _db.GetAllSpecimens();
            _allPanels = _db.GetAllPanels();
            ApplySpecimenFilter();
            foreach (var p in _allPanels) Panels.Add(p);
            SelectedPanel = Panels.FirstOrDefault();
            UpdatePreview();
        }

        public void SelectSpecimen(string accessionNumber, string? reportType = null)
        {
            if (!string.IsNullOrWhiteSpace(reportType) && ReportTypes.Contains(reportType))
                SelectedReportType = reportType;

            if (_allSpecimens.Count == 0)
                _allSpecimens = _db.GetAllSpecimens();
            var match = _allSpecimens.FirstOrDefault(s => s.AccessionNumber == accessionNumber);
            if (match != null && !match.MatchesFilter(_specimenFilter))
            {
                _specimenFilter = string.Empty;
                OnPropertyChanged(nameof(SpecimenFilter));
            }
            ApplySpecimenFilter(accessionNumber);
        }

        public void AnnounceStatus() =>
            _main?.SetStatus(ScreenStatus.Reports(SelectedReportType));

        public void Refresh()
        {
            var selSpecimen = SelectedSpecimen?.AccessionNumber;
            var selPanel = SelectedPanel?.PanelId;

            _allSpecimens = _db.GetAllSpecimens();
            ApplySpecimenFilter(selSpecimen);

            Panels.Clear();
            _allPanels = _db.GetAllPanels();
            foreach (var p in _allPanels) Panels.Add(p);
            SelectedPanel = selPanel != null
                ? Panels.FirstOrDefault(p => p.PanelId == selPanel) ?? Panels.FirstOrDefault()
                : Panels.FirstOrDefault();

            UpdatePreview();
        }

        private void ApplySpecimenFilter(string? preferredAccession = null)
        {
            preferredAccession ??= SelectedSpecimen?.AccessionNumber;
            Specimens.Clear();
            foreach (var s in _allSpecimens.Where(x => x.MatchesFilter(_specimenFilter)))
                Specimens.Add(s);
            SelectedSpecimen = preferredAccession != null
                ? Specimens.FirstOrDefault(s => s.AccessionNumber == preferredAccession)
                    ?? Specimens.FirstOrDefault()
                : Specimens.FirstOrDefault();
        }

        private ReportType GetReportType() => SelectedReportType switch
        {
            "Specimen Summary" => ReportType.SpecimenSummary,
            "Panel Summary" => ReportType.PanelSummary,
            "Analysis Results" => ReportType.AnalysisResults,
            "Clinical Identification" => ReportType.ClinicalIdentification,
            "Panel Antigram" => ReportType.PanelAntigram,
            "All Panels" => ReportType.AllPanels,
            "Pending Work" => ReportType.PendingWork,
            "Bench Worksheet" => ReportType.BenchWorksheet,
            _ => ReportType.AllSpecimens
        };

        // Counts preview requests, so a background preview that finishes after a newer one is dropped.
        private int _previewGeneration;

        /// <summary>
        /// Regenerates the preview. On the UI thread the report is built on a background thread
        /// (whole-database reports read every specimen) and shown when it finishes; without a
        /// dispatcher (tests) it is built inline, so <see cref="PreviewText"/> is current on return.
        /// </summary>
        private void UpdatePreview()
        {
            OnPropertyChanged(nameof(NeedsSpecimen));
            OnPropertyChanged(nameof(NeedsPanel));
            OnPropertyChanged(nameof(ShowSendToLis));
            (SendToLisCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
            var type = GetReportType();
            var accession = SelectedSpecimen?.AccessionNumber;
            var panelId = SelectedPanel?.PanelId;
            var generation = ++_previewGeneration;
            if (System.Threading.SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext)
                _ = UpdatePreviewInBackgroundAsync(generation, type, accession, panelId);
            else
                PreviewText = GeneratePreview(type, accession, panelId);
        }

        private string GeneratePreview(ReportType type, string? accession, int? panelId)
        {
            try
            {
                return _reportService.GeneratePreviewText(type, accession, panelId);
            }
            catch (System.Exception ex)
            {
                return $"Error generating report: {ex.Message}";
            }
        }

        private async Task UpdatePreviewInBackgroundAsync(int generation, ReportType type, string? accession, int? panelId)
        {
            // GeneratePreview turns every failure into the preview's error text, so this task never faults.
            var text = await RunBusyAsync(Strings.Reports_Msg_GeneratingReportPreview,
                () => GeneratePreview(type, accession, panelId), _main);
            if (generation == _previewGeneration)
                PreviewText = text;
        }

        public static bool CanSharePreview(string? text) =>
            !string.IsNullOrWhiteSpace(text) &&
            !text.StartsWith("Error generating", StringComparison.OrdinalIgnoreCase);

        public static IReadOnlyList<string> PrintLines(string title, string body)
        {
            var lines = new List<string> { title };
            foreach (var line in (body ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
                lines.Add(line.TrimEnd());
            return lines;
        }

        private void CopyPreview()
        {
            if (!CanSharePreview(PreviewText)) return;
            try
            {
                Clipboard.SetText(PreviewText);
                _main?.SetStatus(Strings.Reports_Msg_ReportCopiedClipboard);
            }
            catch (Exception ex)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Reports_Msg_CouldNotCopyReport), ex.Message), Strings.Reports_Msg_Copy,
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void PrintPreview()
        {
            if (!CanSharePreview(PreviewText)) return;
            try
            {
                var dialog = new System.Windows.Controls.PrintDialog();
                if (dialog.ShowDialog() != true) return;
                var width = dialog.PrintableAreaWidth > 0 ? dialog.PrintableAreaWidth : 816;
                var height = dialog.PrintableAreaHeight > 0 ? dialog.PrintableAreaHeight : 1056;
                var logo = GetReportType() == ReportType.ClinicalIdentification ? ReportLogo.Resolve(AppSettings.Current) : null;
                var doc = BuildPrintDocument(SelectedReportType, PreviewText, width, height, logo);
                dialog.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator,
                    $"{SelectedReportType} report");
                _reportService.RecordPrint(GetReportType(), SelectedSpecimen?.AccessionNumber,
                    SelectedPanel?.PanelId, PreviewText, RecipientOrNull);
                _main?.SetStatus(Strings.Format(nameof(Strings.Reports_Msg_SentPrinter), SelectedReportType));
            }
            catch (Exception ex)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Reports_Msg_PrintFailed), ex.Message), Strings.Reports_Msg_Print,
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public static FlowDocument BuildPrintDocument(string title, string body, double pageWidth, double pageHeight,
            string? logoPath = null)
        {
            var doc = new FlowDocument
            {
                PageWidth = pageWidth,
                PageHeight = pageHeight,
                PagePadding = new Thickness(48),
                ColumnWidth = Math.Max(96, pageWidth - 96),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11
            };
            // The report template's logo (#37), top right of the first page.
            if (logoPath != null)
            {
                try
                {
                    var image = new System.Windows.Media.Imaging.BitmapImage();
                    image.BeginInit();
                    image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    image.UriSource = new Uri(logoPath);
                    image.EndInit();
                    doc.Blocks.Add(new BlockUIContainer(new System.Windows.Controls.Image
                    {
                        Source = image,
                        Height = ReportLogo.DrawHeightPoints * 96 / 72,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Stretch = Stretch.Uniform,
                    }));
                }
                catch (Exception ex) when (ex is System.IO.IOException or NotSupportedException or InvalidOperationException or ArgumentException)
                {
                    AppLog.Info($"Report logo not printed: {ex.Message}");
                }
            }
            doc.Blocks.Add(new Paragraph(new Run(title))
            {
                FontWeight = FontWeights.Bold,
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 12)
            });
            foreach (var line in PrintLines(title, body).Skip(1))
                doc.Blocks.Add(new Paragraph(new Run(line)) { Margin = new Thickness(0) });
            return doc;
        }

        /// <summary>Sends the selected specimen's result to the LIS now. Returns null when nothing is selected.</summary>
        public Services.Lis.LisSendResult? SendSelectedToLis()
        {
            if (_lis == null || SelectedSpecimen is not { } specimen) return null;
            return _lis.SendNow(specimen.AccessionNumber);
        }

        private async Task SendToLisAsync()
        {
            if (_lis == null || SelectedSpecimen is not { } specimen) return;
            var accession = specimen.AccessionNumber;
            Services.Lis.LisSendResult result;
            try
            {
                result = await RunBusyAsync(Strings.Reports_Msg_WritingHL7Message, () => _lis.SendNow(accession), _main);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or ArgumentException)
            {
                MessageBox.Show(ex.Message, Strings.Reports_Msg_SendLIS, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _main?.SetStatus(result.Describe());
            if (!result.Sent)
                MessageBox.Show(result.Describe() + Strings.Reports_Msg_ToolsLISMessageLogListsRecent, Strings.Reports_Msg_SendLIS,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private async Task ExportCsvAsync()
        {
            var dlg = new SaveFileDialog { Filter = "CSV Files|*.csv", DefaultExt = "csv" };
            if (dlg.ShowDialog() != true) return;
            var (type, file, accession, panelId, recipient) =
                (GetReportType(), dlg.FileName, SelectedSpecimen?.AccessionNumber, SelectedPanel?.PanelId, RecipientOrNull);
            try
            {
                await RunBusyAsync(Strings.Reports_Msg_ExportingCSV,
                    () => _reportService.ExportToCsv(type, file, accession, panelId, recipient), _main);
                _main?.SetStatus(Strings.Format(nameof(Strings.Reports_Msg_CSVExported), dlg.FileName));
                MessageBox.Show(Strings.Reports_Msg_CSVExportedSuccessfully, Strings.Reports_Msg_Export, MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (System.Exception ex)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Reports_Msg_ExportFailed), ex.Message), Strings.Reports_Msg_Error, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task ExportPdfAsync()
        {
            var dlg = new SaveFileDialog { Filter = "PDF Files|*.pdf", DefaultExt = "pdf" };
            if (dlg.ShowDialog() != true) return;
            var (type, file, accession, panelId, recipient) =
                (GetReportType(), dlg.FileName, SelectedSpecimen?.AccessionNumber, SelectedPanel?.PanelId, RecipientOrNull);
            try
            {
                await RunBusyAsync(Strings.Reports_Msg_ExportingPDF,
                    () => _reportService.ExportToPdf(type, file, accession, panelId, recipient), _main);
                _main?.SetStatus(Strings.Format(nameof(Strings.Reports_Msg_PDFExported), dlg.FileName));
                MessageBox.Show(Strings.Reports_Msg_PDFExportedSuccessfully, Strings.Reports_Msg_Export, MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (System.Exception ex)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.Reports_Msg_ExportFailed), ex.Message), Strings.Reports_Msg_Error, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}

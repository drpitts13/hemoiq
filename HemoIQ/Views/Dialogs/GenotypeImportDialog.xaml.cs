using System;
using System.IO;
using System.Linq;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// Tools > Import Molecular Genotype Report: parse, preview (unknown alleles, conflicts with the
    /// recorded serologic phenotype), confirm the sample-to-MRN match, then one audited transaction.
    /// The logic is <see cref="GenotypeReportImport"/>.
    /// </summary>
    public partial class GenotypeImportDialog : Window
    {
        private readonly DatabaseService _db;
        private GenotypeReport? _report;
        private GenotypeImportPreview? _preview;
        private string _path = string.Empty;

        public GenotypeImportDialog(DatabaseService db, string? mrn = null)
        {
            InitializeComponent();
            _db = db;
            MrnBox.Text = mrn ?? string.Empty;
        }

        /// <summary>Loads a report file (also used by tests instead of the file picker).</summary>
        public void LoadFile(string path)
        {
            _path = path;
            FileBox.Text = path;
            _report = GenotypeReportImport.Parse(File.ReadAllText(path));
            SampleBox.ItemsSource = _report.SampleIds;
            var mrn = MrnBox.Text.Trim();
            SampleBox.SelectedItem = _report.SampleIds.FirstOrDefault(s => string.Equals(s, mrn, StringComparison.Ordinal))
                                     ?? _report.SampleIds.FirstOrDefault();
            Refresh();
        }

        private void BrowseClick(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Molecular genotype report",
                Filter = "Genotyping report (*.csv;*.tsv;*.txt)|*.csv;*.tsv;*.txt|All files (*.*)|*.*",
            };
            if (dlg.ShowDialog(this) == true) LoadFile(dlg.FileName);
        }

        private void RefreshPreview(object sender, RoutedEventArgs e) => Refresh();

        private void ConfirmChanged(object sender, RoutedEventArgs e) => UpdateImportButton();

        private void Refresh()
        {
            ConfirmMatchCheck.IsChecked = false;
            if (_report == null || SampleBox.SelectedItem is not string sample)
            {
                _preview = null;
                PreviewGrid.ItemsSource = null;
                MessageText.Text = _report?.Errors.Count > 0 ? string.Join(" ", _report.Errors) : "Choose a report file.";
                UpdateImportButton();
                return;
            }
            _preview = GenotypeReportImport.Preview(_report, sample, MrnBox.Text, _db);
            PreviewGrid.ItemsSource = _preview.Lines;
            var parts = new System.Collections.Generic.List<string>();
            if (_preview.Errors.Count > 0) parts.Add("Cannot import: " + string.Join(" ", _preview.Errors));
            else parts.Add(_preview.MatchSentence);
            if (_preview.UnknownCount > 0) parts.Add($"{_preview.UnknownCount} gene(s) have alleles not in the ISBT catalog; they are stored without a prediction.");
            if (_preview.ConflictCount > 0) parts.Add($"{_preview.ConflictCount} gene(s) conflict with recorded typing or the printed phenotype; review before importing.");
            MessageText.Text = string.Join(" ", parts);
            UpdateImportButton();
        }

        private void UpdateImportButton() =>
            ImportButton.IsEnabled = _preview?.CanImport == true && ConfirmMatchCheck.IsChecked == true && _db.Session.CanRecord;

        private void ImportClick(object sender, RoutedEventArgs e)
        {
            if (_preview == null) return;
            try
            {
                GenotypeReportImport.Import(_db, _preview, _path, ConfirmMatchCheck.IsChecked == true);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
            {
                MessageBox.Show(ex.Message, "Import molecular genotype report", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            DialogResult = true;
        }
    }
}

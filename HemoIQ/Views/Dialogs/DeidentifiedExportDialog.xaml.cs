using System;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>Tools > Export De-identified Cases (#19): scope, date handling, then a ZIP written off the UI thread.</summary>
    public partial class DeidentifiedExportDialog : Window
    {
        private readonly DatabaseService _db;
        private readonly DialogBusy _busy;

        public DeidentifiedExportDialog(DatabaseService db, string? accession = null)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
            InitializeComponent();
            _busy = new DialogBusy(this);
            AccessionBox.Text = accession ?? "";
            FromPicker.SelectedDate = DateTime.Today.AddMonths(-1);
            ToPicker.SelectedDate = DateTime.Today;
            if (string.IsNullOrWhiteSpace(accession)) RangeRadio.IsChecked = true;
            if (!AccessControl.Can(db, Permission.ExportDeidentifiedCases))
            {
                ExportButton.IsEnabled = false;
                ExportButton.ToolTip = "Your role may not export de-identified cases (Supervisor or above by default).";
            }
        }

        public DeidExportResult? Result { get; private set; }

        /// <summary>The options the dialog's controls describe, or null with a reason when they are incomplete.</summary>
        public DeidExportOptions? Options(out string? problem)
        {
            problem = null;
            var mode = YearRadio.IsChecked == true ? DeidDateMode.YearOnly : DeidDateMode.Shift;
            if (OneSpecimenRadio.IsChecked == true)
            {
                if (string.IsNullOrWhiteSpace(AccessionBox.Text)) { problem = "Enter the accession number to export."; return null; }
                return new DeidExportOptions(AccessionBox.Text.Trim(), null, null, mode);
            }
            if (FromPicker.SelectedDate is not DateTime from || ToPicker.SelectedDate is not DateTime to)
            {
                problem = "Choose both dates.";
                return null;
            }
            if (to < from) { problem = "The end date is before the start date."; return null; }
            return new DeidExportOptions(null, from, to, mode);
        }

        private async void Export_Click(object sender, RoutedEventArgs e)
        {
            if (Options(out var problem) is not DeidExportOptions options)
            {
                MessageBox.Show(problem, "Export De-identified Cases", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            // #32: review every free-text value (automatic removals highlighted) before anything is written.
            DeidReview review;
            try
            {
                review = await _busy.RunAsync("Preparing the free-text review...", () => DeidentifiedExport.PrepareReview(_db, options));
            }
            catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException)
            {
                MessageBox.Show(ex.Message, "Export De-identified Cases", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (review.Fields.Count > 0 && new DeidReviewDialog(review) { Owner = this }.ShowDialog() != true) return;
            var save = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export De-identified Cases",
                Filter = "ZIP package (*.zip)|*.zip",
                FileName = $"hemoiq-deidentified-{DateTime.Now:yyyyMMdd-HHmm}.zip",
            };
            if (save.ShowDialog(this) != true) return;
            try
            {
                Result = await _busy.RunAsync("Exporting...", () => DeidentifiedExport.Export(_db, review, save.FileName));
            }
            catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.IO.IOException)
            {
                MessageBox.Show(ex.Message, "Export De-identified Cases", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            MessageBox.Show($"Exported {Result.Cases} case(s) to\n{Result.Path}\n\n{Result.FreeTextFields} free-text comment(s) are included. " +
                            DeidentifiedExport.FreeTextWarning,
                "Export De-identified Cases", MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
        }
    }
}

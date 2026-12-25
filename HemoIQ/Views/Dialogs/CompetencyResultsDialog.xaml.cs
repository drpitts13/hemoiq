using System.Collections.Generic;
using System.Windows;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>Supervisor view of the competency records in the laboratory database, with CSV export.</summary>
    public partial class CompetencyResultsDialog : Window
    {
        private readonly IReadOnlyList<CompetencyRecord> _records;

        public CompetencyResultsDialog(IReadOnlyList<CompetencyRecord> records)
        {
            InitializeComponent();
            _records = records;
            ResultsGrid.ItemsSource = records;
            DetailBox.Text = records.Count == 0 ? "No competency sessions have been recorded." : "Select a result to see each case.";
        }

        private void ResultsGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) =>
            DetailBox.Text = ResultsGrid.SelectedItem is CompetencyRecord r ? r.Detail : DetailBox.Text;

        private void ExportClick(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export competency results",
                Filter = "CSV (*.csv)|*.csv",
                FileName = $"hemoiq-competency-{System.DateTime.Now:yyyyMMdd}.csv",
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                System.IO.File.WriteAllText(dlg.FileName, TrainingScoring.ToCsv(_records), new System.Text.UTF8Encoding(true));
            }
            catch (System.Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException)
            {
                MessageBox.Show(ex.Message, "Export competency results", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            MessageBox.Show($"Exported {_records.Count} result(s) to {dlg.FileName}.", "Export competency results",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void CloseClick(object sender, RoutedEventArgs e) => Close();
    }
}

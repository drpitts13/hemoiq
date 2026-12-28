using HemoIQ.Resources;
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
            DetailBox.Text = records.Count == 0 ? Strings.CompetencyResultsDialog_Msg_NoCompetencySessionsHaveBeenRecorded : Strings.CompetencyResultsDialog_Msg_SelectResultSeeEachCase;
        }

        private void ResultsGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) =>
            DetailBox.Text = ResultsGrid.SelectedItem is CompetencyRecord r ? r.Detail : DetailBox.Text;

        private void ExportClick(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = Strings.CompetencyResultsDialog_Msg_ExportCompetencyResults,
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
                MessageBox.Show(ex.Message, Strings.CompetencyResultsDialog_Msg_ExportCompetencyResults, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            MessageBox.Show(Strings.Format(nameof(Strings.CompetencyResultsDialog_Msg_ExportedResultS), _records.Count, dlg.FileName), Strings.CompetencyResultsDialog_Msg_ExportCompetencyResults,
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void CloseClick(object sender, RoutedEventArgs e) => Close();
    }
}

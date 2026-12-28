using HemoIQ.Resources;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Services;
using HemoIQ.ViewModels;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// The competency session in training mode: the chosen cases, scoring each against its known
    /// answer, and recording the result. Works only on the training database; the one write to the
    /// laboratory database is <see cref="TrainingSession.Finish"/>.
    /// </summary>
    public partial class TrainingCasesWindow : Window
    {
        public sealed record CaseRow(string Id, string Accession, string Title, string Scenario, string Status);

        private readonly MainViewModel _main;
        private readonly TrainingSession _session;

        public TrainingCasesWindow(MainViewModel main, TrainingSession session)
        {
            InitializeComponent();
            _main = main;
            _session = session;
            Reload();
        }

        private DatabaseService TrainingDb => _main.Database;

        private void Reload(string? keep = null)
        {
            keep ??= (CasesGrid.SelectedItem as CaseRow)?.Id;
            var rows = _session.Cases.Select(c => new CaseRow(c.Id, c.Accession, c.Title, c.Scenario,
                _session.Scores.TryGetValue(c.Id, out var s) ? s.VerdictLabel : Strings.TrainingCasesWindow_Msg_NotScored)).ToList();
            CasesGrid.ItemsSource = rows;
            CasesGrid.SelectedItem = rows.FirstOrDefault(r => r.Id == keep) ?? rows.FirstOrDefault();
            var scored = _session.Scores.Count;
            SessionText.Text = _session.Finished
                ? Strings.Format(nameof(Strings.TrainingCasesWindow_Msg_TRAININGMODENotPatientDataSession), _session.TraineeLogin)
                : Strings.Format(nameof(Strings.TrainingCasesWindow_Msg_TRAININGMODENotPatientDataTrainee), _session.TraineeLogin, scored, _session.CaseIds.Count);
            ScoreButton.IsEnabled = !_session.Finished;
            FinishButton.IsEnabled = !_session.Finished;
        }

        private void CasesGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (CasesGrid.SelectedItem is CaseRow row && _session.Scores.TryGetValue(row.Id, out var score))
                FeedbackBox.Text = score.Feedback;
            else if (CasesGrid.SelectedItem is CaseRow r)
                FeedbackBox.Text = $"{r.Id}: {r.Scenario}";
        }

        private void CasesGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e) => OpenClick(sender, e);

        private void OpenClick(object sender, RoutedEventArgs e)
        {
            if (CasesGrid.SelectedItem is not CaseRow row) return;
            _main.OpenSpecimenAnalysis(row.Accession);
            Owner?.Activate();
        }

        private void ScoreClick(object sender, RoutedEventArgs e)
        {
            if (CasesGrid.SelectedItem is not CaseRow row) return;
            var specimen = TrainingDb.GetSpecimen(row.Accession);
            if (specimen is { HasFinalCall: false } &&
                MessageBox.Show(this, Strings.Format(nameof(Strings.TrainingCasesWindow_Msg_NoIdentificationConfirmedYetConfirmAnalysis), row.Accession), Strings.TrainingCasesWindow_Msg_ScoreCase,
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try
            {
                var score = _session.ScoreCase(TrainingDb, row.Id);
                FeedbackBox.Text = score.Feedback;
            }
            catch (System.Exception ex) when (ex is System.ArgumentException or System.InvalidOperationException)
            {
                MessageBox.Show(this, ex.Message, Strings.TrainingCasesWindow_Msg_ScoreCase, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Reload(row.Id);
        }

        private void FinishClick(object sender, RoutedEventArgs e)
        {
            if (!_session.AllScored)
            {
                var left = _session.CaseIds.Where(id => !_session.Scores.ContainsKey(id)).ToList();
                MessageBox.Show(this, Strings.Format(nameof(Strings.TrainingCasesWindow_Msg_ScoreEveryCaseBeforeFinishingNot), string.Join(", ", left)), Strings.TrainingCasesWindow_Msg_FinishSession,
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var preview = TrainingScoring.Record(_session.TraineeLogin, _session.CaseIds.Select(id => _session.Scores[id]).ToList(), System.DateTime.Now);
            if (MessageBox.Show(this, Strings.Format(nameof(Strings.TrainingCasesWindow_Msg_RecordCompetencyResultLaboratoryDatabaseTrainee), preview.TraineeLogin, preview.Summary, preview.ScorePercent),
                    Strings.TrainingCasesWindow_Msg_FinishSession, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try
            {
                var record = _session.Finish(System.DateTime.Now);
                MessageBox.Show(this, Strings.Format(nameof(Strings.TrainingCasesWindow_Msg_CompetencyResultRecordedScore), record.Summary, record.ScorePercent), Strings.TrainingCasesWindow_Msg_FinishSession,
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (System.Exception ex) when (ex is System.ArgumentException or System.InvalidOperationException or System.UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, Strings.TrainingCasesWindow_Msg_FinishSession, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Reload();
        }

        private void CloseClick(object sender, RoutedEventArgs e) => Hide();

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // Closing with the window's X only hides it, so the scores stay with the session; the
            // window closes for good when training mode ends.
            if (!_allowClose)
            {
                e.Cancel = true;
                Hide();
            }
            base.OnClosing(e);
        }

        private bool _allowClose;

        /// <summary>Closes the window for good (training mode is ending).</summary>
        public void CloseForGood()
        {
            _allowClose = true;
            Close();
        }
    }
}

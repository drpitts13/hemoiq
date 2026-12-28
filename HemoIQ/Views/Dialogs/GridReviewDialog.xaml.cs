using HemoIQ.Resources;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// Second-technologist review of a specimen's reaction grid (round 2 #16). Lists every graded
    /// tube, highlights grades changed since the last review and the reviewer's discrepancies, and
    /// records the review (verified or discrepant). The database checks that the reviewer did not
    /// enter grades on the specimen and audits the review.
    /// </summary>
    public partial class GridReviewDialog : Window
    {
        private readonly DatabaseService _db;
        private readonly string _accession;
        private readonly LabSettings _settings;
        private List<GridReviewRow> _rows = new();

        /// <summary>True when a review was recorded.</summary>
        public bool Recorded { get; private set; }

        public GridReviewDialog(DatabaseService db, string accession, LabSettings settings, bool canRecord)
        {
            InitializeComponent();
            _db = db;
            _accession = accession;
            _settings = settings;
            RecordButton.IsEnabled = canRecord;
            Reload();
        }

        /// <summary>The rows shown (tests set second readings on them).</summary>
        public IReadOnlyList<GridReviewRow> Rows => _rows;

        private void Reload()
        {
            _rows = GridReviewService.Rows(_db, _accession);
            RowsGrid.ItemsSource = _rows;
            var entered = GridReviewService.GradeEnteredBy(_db, _accession);
            HeaderText.Text = Strings.Format(nameof(Strings.GridReviewDialog_Msg_GradedTubeSGradesEnteredYou), _accession, _rows.Count, (entered.Count == 0 ? Strings.GridReviewDialog_Msg_NobodyYet : string.Join(", ", entered)), _db.Session.CurrentLogin);
            var status = GridReviewService.Status(_db, _accession, _settings);
            StatusText.Text = status.Text + (status.ChangedSinceReview.Count == 0 ? "" : Strings.GridReviewDialog_Msg_Changed + string.Join("; ", status.ChangedSinceReview.Take(10)));
        }

        /// <summary>The discrepancy lines the review would record.</summary>
        public List<string> Discrepancies() =>
            _rows.Where(r => r.IsDiscrepant)
                .Select(r => Strings.Format(nameof(Strings.GridReviewDialog_Msg_CellEnteredSecondReading), r.Run, r.Cell, r.Phase, r.Entered, r.SecondReading.Trim()))
                .ToList();

        private void RecordClick(object sender, RoutedEventArgs e)
        {
            RowsGrid.CommitEdit();
            var discrepancies = Discrepancies();
            try
            {
                _db.RecordGridReview(_accession, discrepancies, NotesBox.Text);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, Strings.GridReviewDialog_Msg_GridReview, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Recorded = true;
            MessageBox.Show(this, discrepancies.Count == 0
                    ? Strings.GridReviewDialog_Msg_GridVerifiedAnyLaterChangeGrade
                    : Strings.Format(nameof(Strings.GridReviewDialog_Msg_DiscrepancyIesRecordedCorrectGridReactions), discrepancies.Count),
                Strings.GridReviewDialog_Msg_GridReview, MessageBoxButton.OK, discrepancies.Count == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
            Reload();
        }
    }
}

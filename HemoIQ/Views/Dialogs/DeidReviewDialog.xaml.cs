using HemoIQ.Resources;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// The free-text review before a de-identified export (#32): every distinct free-text value with
    /// its automatic removals highlighted; the reviewer removes more or restores with a reason.
    /// OK (Export reviewed text) means the reviewed text is approved; the caller writes the package.
    /// </summary>
    public partial class DeidReviewDialog : Window
    {
        private readonly DeidReview _review;

        public DeidReviewDialog(DeidReview review)
        {
            _review = review ?? throw new ArgumentNullException(nameof(review));
            InitializeComponent();
            RefreshList(0);
        }

        /// <summary>One value in the left list.</summary>
        public sealed record FieldRow(DeidFreeTextField Field, string Location, string Summary);

        /// <summary>One removal in the grid.</summary>
        public sealed record RedactionRow(DeidSegment Segment, string Original, string ExportedAs, string Why, string Status, string? Reason);

        private DeidFreeTextField? Selected => (FieldsList.SelectedItem as FieldRow)?.Field;

        private void RefreshList(int select)
        {
            var rows = _review.Fields.Select(f => new FieldRow(f, f.Location,
                (f.RedactionCount == 0 ? Strings.DeidReviewDialog_Msg_NothingRemoved : $"{f.RedactionCount} removed") + " · " + Preview(f.FinalText))).ToList();
            FieldsList.ItemsSource = rows;
            if (rows.Count > 0) FieldsList.SelectedIndex = Math.Clamp(select, 0, rows.Count - 1);
            SummaryText.Text = Strings.Format(nameof(Strings.DeidReviewDialog_Msg_CaseSFreeTextValueS), _review.Cases, _review.Fields.Count, _review.AutomaticRedactions, _review.ManualRedactions, _review.Restorations);
            ShowSelected();
        }

        private static string Preview(string text)
        {
            var oneLine = text.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
            return oneLine.Length <= 60 ? oneLine : oneLine[..60] + "…";
        }

        private void FieldsList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowSelected();

        private void ShowSelected()
        {
            PreviewText.Inlines.Clear();
            var field = Selected;
            if (field == null)
            {
                RedactionsGrid.ItemsSource = null;
                return;
            }
            foreach (var seg in field.Segments)
            {
                var run = new Run(seg.Text);
                if (seg.IsRedacted)
                {
                    run.SetResourceReference(TextElement.BackgroundProperty,
                        seg.Kind == DeidRedactionKind.Manual ? "DangerBackground" : "WarningBackground");
                    run.FontWeight = FontWeights.SemiBold;
                }
                else if (seg.Restored)
                {
                    run.SetResourceReference(TextElement.BackgroundProperty, "SuccessBackground");
                    run.TextDecorations = TextDecorations.Underline;
                }
                PreviewText.Inlines.Add(run);
            }
            RedactionsGrid.ItemsSource = field.Segments.Where(s => s.Kind != null).Select(s => new RedactionRow(
                s, s.Original, s.Replacement ?? "", Why(s.Kind!.Value),
                s.Restored ? "restored" : s.Kind == DeidRedactionKind.Manual ? Strings.DeidReviewDialog_Msg_RemovedYou :
                s.CanRestore ? Strings.DeidReviewDialog_Msg_RemovedAutomatically : Strings.DeidReviewDialog_Msg_RemovedAutomaticallyCannotRestored,
                s.RestoreReason)).ToList();
        }

        public static string Why(DeidRedactionKind kind) => kind switch
        {
            DeidRedactionKind.KnownIdentifier => Strings.DeidReviewDialog_Msg_KnownIdentifierMRNAccessionFullName,
            DeidRedactionKind.PatientNamePart => Strings.DeidReviewDialog_Msg_PartPatientSName,
            DeidRedactionKind.Operator => Strings.DeidReviewDialog_Msg_OperatorInitials,
            DeidRedactionKind.MrnPattern => Strings.DeidReviewDialog_Msg_LooksLikeMRN,
            DeidRedactionKind.LongNumber => Strings.DeidReviewDialog_Msg_LongNumber,
            DeidRedactionKind.Date => Strings.DeidReviewDialog_Msg_DateShifted,
            _ => Strings.DeidReviewDialog_Msg_RemovedReviewer,
        };

        private int SelectedIndex => Math.Max(0, FieldsList.SelectedIndex);

        private void Restore_Click(object sender, RoutedEventArgs e)
        {
            if (Selected is not { } field || RedactionsGrid.SelectedItem is not RedactionRow row) { Warn(Strings.DeidReviewDialog_Msg_SelectRemovalListFirst); return; }
            try
            {
                field.Restore(row.Segment, ReasonBox.Text);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                Warn(ex.Message);
                return;
            }
            ReasonBox.Clear();
            RefreshList(SelectedIndex);
        }

        private void Undo_Click(object sender, RoutedEventArgs e)
        {
            if (Selected is not { } field || RedactionsGrid.SelectedItem is not RedactionRow row) { Warn(Strings.DeidReviewDialog_Msg_SelectRemovalListFirst); return; }
            if (row.Segment.Restored) field.Unrestore(row.Segment);
            else if (row.Segment.Kind == DeidRedactionKind.Manual) field.Unredact(row.Segment);
            else { Warn(Strings.DeidReviewDialog_Msg_OnlyRestorationRemovalYouMadeCan); return; }
            RefreshList(SelectedIndex);
        }

        private void Redact_Click(object sender, RoutedEventArgs e)
        {
            var text = RedactBox.Text.Trim();
            if (text.Length == 0) { Warn(Strings.DeidReviewDialog_Msg_TypeTextRemove); return; }
            var count = EverywhereCheck.IsChecked == true ? _review.RedactEverywhere(text) : Selected?.Redact(text) ?? 0;
            if (count == 0) { Warn(Strings.Format(nameof(Strings.DeidReviewDialog_Msg_WasNotFoundKeptText), text)); return; }
            RedactBox.Clear();
            RefreshList(SelectedIndex);
        }

        private void Export_Click(object sender, RoutedEventArgs e) => DialogResult = true;

        private void Warn(string message) =>
            MessageBox.Show(this, message, Strings.DeidReviewDialog_Msg_ReviewFreeText, MessageBoxButton.OK, MessageBoxImage.Information);
    }
}

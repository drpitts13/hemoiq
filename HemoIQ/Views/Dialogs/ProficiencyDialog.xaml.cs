using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using Panel = HemoIQ.Models.Panel;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// Tools &gt; Proficiency Testing (#50): survey cases, the laboratory's answer, the graded answer and the
    /// trend per technologist. Survey data never becomes a clinical specimen (see <see cref="ProficiencyTesting"/>).
    /// </summary>
    public partial class ProficiencyDialog : Window
    {
        private sealed record PanelChoice(Panel? Panel, string Display);

        private sealed record GradeChoice(string Value, string Display);

        private readonly DatabaseService _db;
        private List<ProficiencySurveyCase> _cases = new();
        private ProficiencySurveyCase? _current;
        private ProficiencyPanel _panel = new();
        private List<ProficiencyGradeRow> _grades = new();
        private bool _loading;

        public ProficiencyDialog(DatabaseService db)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
            InitializeComponent();
            PanelBox.ItemsSource = new[] { new PanelChoice(null, "(choose the panel)") }
                .Concat(db.GetAllPanels().Where(p => p.IsActive).Select(p => new PanelChoice(p, $"{p.Name} lot {p.LotNumber}".Trim())))
                .ToList();
            GradeBox.ItemsSource = ProficiencyGrade.All.Select(g => new GradeChoice(g, ProficiencyGrade.Display(g))).ToList();
            var canRecord = AccessControl.Can(db, Permission.RecordResults);
            NewButton.IsEnabled = SaveButton.IsEnabled = RecordAnswerButton.IsEnabled = RecordGradeButton.IsEnabled = canRecord;
            Reload(null);
        }

        private void Reload(int? select)
        {
            _cases = _db.GetProficiencyCases();
            CasesGrid.ItemsSource = _cases;
            TrendGrid.ItemsSource = ProficiencyTesting.Trend(_cases);
            var pick = select is int id ? _cases.Find(c => c.Id == id) : null;
            if (pick != null) CasesGrid.SelectedItem = pick;
            else Show(null);
        }

        private void Show(ProficiencySurveyCase? c)
        {
            _loading = true;
            try
            {
                _current = c;
                ProgramBox.Text = c?.Program ?? "CAP J";
                SurveyBox.Text = c?.SurveyId ?? "";
                SpecimenBox.Text = c?.SpecimenId ?? "";
                ReceivedBox.Text = c?.ReceivedDate ?? DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                TechnologistBox.Text = c?.Technologist ?? _db.Session.CurrentLogin;
                _panel = c == null ? new ProficiencyPanel() : ProficiencyTesting.ParsePanel(c.PanelJson);
                _grades = c == null ? new List<ProficiencyGradeRow>() : ProficiencyTesting.ParseGrades(c.GradesJson);
                PanelBox.SelectedIndex = c == null ? 0 : -1;
                PanelBox.Text = _panel.Display;
                GradesGrid.ItemsSource = _grades;
                AnswerBox.Text = c?.LabAnswer ?? "";
                CommentBox.Text = c?.LabComment ?? "";
                GradedBox.Text = c?.GradedAnswer ?? "";
                GradeBox.SelectedValue = c?.ProviderGrade;
                EvidenceBox.Text = c == null ? "Enter a new survey case, or select one above." : ProficiencyTesting.DescribeEvidence(null);
                var editable = c == null || !c.IsAnswered;
                ProgramBox.IsReadOnly = SurveyBox.IsReadOnly = SpecimenBox.IsReadOnly = c != null;
                ReceivedBox.IsReadOnly = TechnologistBox.IsReadOnly = !editable;
                PanelBox.IsEnabled = editable;
                GradesGrid.IsReadOnly = !editable;
                AnswerBox.IsReadOnly = CommentBox.IsReadOnly = c == null || c.IsAnswered;
                GradedBox.IsReadOnly = c == null || !c.IsAnswered || c.IsGraded;
                GradeBox.IsEnabled = c != null && c.IsAnswered && !c.IsGraded;
                StatusText.Text = c == null ? "New survey case" : $"{c.Program} {c.SurveyId} {c.SpecimenId}: {c.Status}";
                ComparisonText.Text = c is { IsGraded: true }
                    ? $"{ProficiencyTesting.Compare(c.LabAnswer, c.GradedAnswer).Summary} Provider grade: {c.ProviderGradeDisplay}."
                    : c is { IsAnswered: true } ? $"Answer recorded by {c.AnsweredBy} at {c.AnsweredAt}. Enter the graded answer when the evaluation arrives." : "";
            }
            finally
            {
                _loading = false;
            }
        }

        private void CasesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CasesGrid.SelectedItem is ProficiencySurveyCase c) Show(c);
        }

        private void PanelBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || PanelBox.SelectedItem is not PanelChoice { Panel: Panel p }) return;
            _panel = ProficiencyTesting.Snapshot(p, _db.GetPanelCells(p.PanelId));
            _grades = ProficiencyTesting.BlankGrades(_panel);
            GradesGrid.ItemsSource = _grades;
        }

        private void NewClick(object sender, RoutedEventArgs e)
        {
            CasesGrid.SelectedItem = null;
            Show(null);
            SurveyBox.Focus();
        }

        private ProficiencySurveyCase FromFields() => new()
        {
            Id = _current?.Id ?? 0,
            Program = ProgramBox.Text,
            SurveyId = SurveyBox.Text,
            SpecimenId = SpecimenBox.Text,
            ReceivedDate = ReceivedBox.Text,
            Technologist = TechnologistBox.Text,
            PanelJson = ProficiencyTesting.ToJson(_panel),
            GradesJson = ProficiencyTesting.ToJson(_grades),
        };

        private bool Try(Action action, string title)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException
                                           or System.Data.Common.DbException)
            {
                MessageBox.Show(this, ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        private void SaveClick(object sender, RoutedEventArgs e)
        {
            GradesGrid.CommitEdit(DataGridEditingUnit.Row, true);
            var survey = FromFields();
            var id = survey.Id;
            if (Try(() =>
                {
                    if (_current == null) id = _db.AddProficiencyCase(survey);
                    else _db.UpdateProficiencyCase(survey);
                }, "Save survey case"))
                Reload(id);
        }

        private void AnalyzeClick(object sender, RoutedEventArgs e)
        {
            GradesGrid.CommitEdit(DataGridEditingUnit.Row, true);
            var problems = ProficiencyTesting.ValidateGrades(_panel, _grades);
            if (problems.Count > 0)
            {
                EvidenceBox.Text = string.Join(Environment.NewLine, problems);
                return;
            }
            EvidenceBox.Text = ProficiencyTesting.DescribeEvidence(ProficiencyTesting.Analyze(FromFields()));
        }

        private void RecordAnswerClick(object sender, RoutedEventArgs e)
        {
            if (_current == null)
            {
                MessageBox.Show(this, "Save the survey case first.", "Record answer", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(this, $"Record \"{AnswerBox.Text.Trim()}\" as the answer reported for {_current.SurveyId} {_current.SpecimenId}? " +
                                      "The answer, panel and grades cannot change afterwards.", "Record answer",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            var id = _current.Id;
            if (Try(() => _db.RecordProficiencyAnswer(id, AnswerBox.Text, CommentBox.Text), "Record answer")) Reload(id);
        }

        private void RecordGradeClick(object sender, RoutedEventArgs e)
        {
            if (_current == null) return;
            var grade = GradeBox.SelectedValue as string ?? "";
            if (MessageBox.Show(this, $"Enter \"{GradedBox.Text.Trim()}\" ({ProficiencyGrade.Display(grade)}) as the graded answer for " +
                                      $"{_current.SurveyId} {_current.SpecimenId}? It cannot change afterwards.", "Enter graded answer",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            var id = _current.Id;
            if (Try(() => _db.RecordProficiencyGrade(id, GradedBox.Text, grade), "Enter graded answer")) Reload(id);
        }

        private void ExportClick(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export proficiency survey history",
                Filter = "CSV (*.csv)|*.csv",
                FileName = $"hemoiq-proficiency-{DateTime.Now:yyyyMMdd}.csv",
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                System.IO.File.WriteAllText(dlg.FileName, ProficiencyTesting.ToCsv(_cases), new System.Text.UTF8Encoding(true));
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "Export", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void CloseClick(object sender, RoutedEventArgs e) => Close();
    }
}

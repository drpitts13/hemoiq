using HemoIQ.Resources;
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
            PanelBox.ItemsSource = new[] { new PanelChoice(null, Strings.ProficiencyDialog_Msg_ChoosePanel) }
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
                ProgramBox.Text = c?.Program ?? Strings.ProficiencyDialog_Msg_CAPJ;
                SurveyBox.Text = c?.SurveyId ?? "";
                SpecimenBox.Text = c?.SpecimenId ?? "";
                ReceivedBox.Text = c?.ReceivedDate ?? DateTime.Today.ToString(Strings.ProficiencyDialog_Msg_YyyyMMDd, System.Globalization.CultureInfo.InvariantCulture);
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
                EvidenceBox.Text = c == null ? Strings.ProficiencyDialog_Msg_EnterNewSurveyCaseSelectOne : ProficiencyTesting.DescribeEvidence(null);
                var editable = c == null || !c.IsAnswered;
                ProgramBox.IsReadOnly = SurveyBox.IsReadOnly = SpecimenBox.IsReadOnly = c != null;
                ReceivedBox.IsReadOnly = TechnologistBox.IsReadOnly = !editable;
                PanelBox.IsEnabled = editable;
                GradesGrid.IsReadOnly = !editable;
                AnswerBox.IsReadOnly = CommentBox.IsReadOnly = c == null || c.IsAnswered;
                GradedBox.IsReadOnly = c == null || !c.IsAnswered || c.IsGraded;
                GradeBox.IsEnabled = c != null && c.IsAnswered && !c.IsGraded;
                StatusText.Text = c == null ? Strings.ProficiencyDialog_Msg_NewSurveyCase : $"{c.Program} {c.SurveyId} {c.SpecimenId}: {c.Status}";
                ComparisonText.Text = c is { IsGraded: true }
                    ? Strings.Format(nameof(Strings.ProficiencyDialog_Msg_ProviderGrade), ProficiencyTesting.Compare(c.LabAnswer, c.GradedAnswer).Summary, c.ProviderGradeDisplay)
                    : c is { IsAnswered: true } ? Strings.Format(nameof(Strings.ProficiencyDialog_Msg_AnswerRecordedEnterGradedAnswerWhen), c.AnsweredBy, c.AnsweredAt) : "";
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
                }, Strings.ProficiencyDialog_Msg_SaveSurveyCase))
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
                MessageBox.Show(this, Strings.ProficiencyDialog_Msg_SaveSurveyCaseFirst, Strings.ProficiencyDialog_Msg_RecordAnswer, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(this, Strings.Format(nameof(Strings.ProficiencyDialog_Msg_RecordAnswerReportedAnswerPanelGrades), AnswerBox.Text.Trim(), _current.SurveyId, _current.SpecimenId), Strings.ProficiencyDialog_Msg_RecordAnswer,
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            var id = _current.Id;
            if (Try(() => _db.RecordProficiencyAnswer(id, AnswerBox.Text, CommentBox.Text), Strings.ProficiencyDialog_Msg_RecordAnswer)) Reload(id);
        }

        private void RecordGradeClick(object sender, RoutedEventArgs e)
        {
            if (_current == null) return;
            var grade = GradeBox.SelectedValue as string ?? "";
            if (MessageBox.Show(this, Strings.Format(nameof(Strings.ProficiencyDialog_Msg_EnterGradedAnswerCannotChangeAfterwards), GradedBox.Text.Trim(), ProficiencyGrade.Display(grade), _current.SurveyId, _current.SpecimenId), Strings.ProficiencyDialog_Msg_EnterGradedAnswer,
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            var id = _current.Id;
            if (Try(() => _db.RecordProficiencyGrade(id, GradedBox.Text, grade), Strings.ProficiencyDialog_Msg_EnterGradedAnswer)) Reload(id);
        }

        private void ExportClick(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = Strings.ProficiencyDialog_Msg_ExportProficiencySurveyHistory,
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
                MessageBox.Show(this, ex.Message, Strings.ProficiencyDialog_Msg_Export, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void CloseClick(object sender, RoutedEventArgs e) => Close();
    }
}

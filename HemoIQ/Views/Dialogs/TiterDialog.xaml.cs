using HemoIQ.Resources;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>Records one antibody titer on a specimen. The database validates and audits the save.</summary>
    public partial class TiterDialog : Window
    {
        private static readonly int[] Dilutions = Enumerable.Range(0, 13).Select(i => 1 << i).ToArray();

        public TiterResult Result { get; private set; } = new();

        private readonly string _accession;

        /// <param name="accession">The specimen the titer is recorded on.</param>
        /// <param name="antibodies">Antibodies to offer (the confirmed or suspected ones), first is preselected.</param>
        public TiterDialog(string accession, IEnumerable<string>? antibodies = null)
        {
            InitializeComponent();
            _accession = accession;
            HeaderText.Text = Strings.Format(nameof(Strings.TiterDialog_Msg_RecordAntibodyTiter), accession);
            var offered = (antibodies ?? Enumerable.Empty<string>()).Where(a => !string.IsNullOrWhiteSpace(a)).Distinct().ToList();
            AntibodyBox.ItemsSource = offered;
            if (offered.Count > 0) AntibodyBox.SelectedIndex = 0;
            MethodBox.ItemsSource = TiterHistory.SuggestedMethods;
            MethodBox.SelectedIndex = 0;
            TiterBox.ItemsSource = Dilutions.Select(d => "1:" + d.ToString(CultureInfo.InvariantCulture)).ToList();
            TiterBox.SelectedIndex = 4;
            TestedOnPicker.SelectedDate = System.DateTime.Today;
        }

        private void OkClick(object sender, RoutedEventArgs e)
        {
            int? score = null;
            var scoreText = ScoreBox.Text.Trim();
            if (scoreText.Length > 0)
            {
                if (!int.TryParse(scoreText, NumberStyles.None, CultureInfo.InvariantCulture, out var s) || s > TiterHistory.MaxScore)
                {
                    MessageBox.Show(Strings.Format(nameof(Strings.TiterDialog_Msg_ScoreMustWholeNumber0Blank), TiterHistory.MaxScore), Strings.TiterDialog_Msg_RecordTiter,
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    ScoreBox.Focus();
                    return;
                }
                score = s;
            }
            var candidate = new TiterResult
            {
                SpecimenId = _accession,
                Antibody = AntibodyBox.Text.Trim(),
                Method = MethodBox.Text.Trim(),
                Titer = TiterBox.SelectedIndex >= 0 ? Dilutions[TiterBox.SelectedIndex] : 0,
                Score = score,
                TestedOn = TestedOnPicker.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
                Notes = NotesBox.Text,
            };
            try
            {
                Result = TiterHistory.Validate(candidate, System.DateTime.Today);
            }
            catch (System.ArgumentException ex)
            {
                MessageBox.Show(ex.Message, Strings.TiterDialog_Msg_RecordTiter, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            DialogResult = true;
        }
    }
}

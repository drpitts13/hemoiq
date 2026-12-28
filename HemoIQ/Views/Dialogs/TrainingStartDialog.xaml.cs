using HemoIQ.Resources;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>Chooses the cases of a competency session before training mode starts.</summary>
    public partial class TrainingStartDialog : Window
    {
        private readonly TrainingCaseLibrary _library;

        public IReadOnlyList<string> CaseIds { get; private set; } = new List<string>();

        public TrainingStartDialog(TrainingCaseLibrary library, string traineeLogin)
        {
            InitializeComponent();
            _library = library;
            TraineeText.Text = Strings.Format(nameof(Strings.TrainingStartDialog_Msg_TraineeSignedWindowsLogin), traineeLogin);
            var counts = new[] { 3, 5, 8, library.Cases.Count }.Where(n => n <= library.Cases.Count).Distinct().ToList();
            CountBox.ItemsSource = counts;
            CountBox.SelectedItem = counts.Contains(5) ? 5 : counts[^1];
        }

        /// <summary>The case ids for <paramref name="count"/> cases, shuffled with <paramref name="seed"/> or in library order.</summary>
        public static List<string> ChooseCases(TrainingCaseLibrary library, int count, int? seed)
        {
            var ids = library.Cases.Select(c => c.Id).ToList();
            if (seed is int s)
            {
                var rng = new System.Random(s);
                ids = ids.OrderBy(_ => rng.Next()).ToList();
            }
            return ids.Take(System.Math.Clamp(count, 1, ids.Count)).ToList();
        }

        private void StartClick(object sender, RoutedEventArgs e)
        {
            var count = CountBox.SelectedItem is int n ? n : _library.Cases.Count;
            CaseIds = ChooseCases(_library, count, RandomCheck.IsChecked == true ? System.Environment.TickCount : null);
            DialogResult = true;
        }
    }
}

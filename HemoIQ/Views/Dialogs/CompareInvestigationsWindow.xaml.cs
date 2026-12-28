using HemoIQ.Resources;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// Read-only side-by-side comparison of two to four investigations of one patient
    /// (<see cref="InvestigationComparison"/>). Nothing in this window changes data.
    /// </summary>
    public partial class CompareInvestigationsWindow : Window
    {
        public sealed class Choice
        {
            public string Accession { get; init; } = string.Empty;
            public string Label { get; init; } = string.Empty;
            public bool IsChecked { get; set; }
        }

        private readonly DatabaseService _db;
        private readonly CriticalTiterTable _critical;
        private readonly List<Choice> _choices;

        /// <summary>The comparison now shown (null when fewer than two investigations are ticked).</summary>
        public InvestigationComparisonResult? Current { get; private set; }

        /// <param name="specimen">The investigation the window opens from; its MRN selects the patient.</param>
        /// <param name="preselect">Accessions ticked at start (the opening specimen and the next most recent when null).</param>
        public CompareInvestigationsWindow(DatabaseService db, Specimen specimen, IEnumerable<string>? preselect = null)
        {
            InitializeComponent();
            _db = db;
            _critical = CriticalTiterTable.From(db.Settings.Current.CriticalTiters);
            var mrn = PatientHistory.NormalizeMrn(specimen.Mrn);
            var all = mrn == null ? new List<Specimen> { specimen } : db.GetSpecimensByMrn(mrn);
            all = all.OrderByDescending(TiterHistory.CollectionDate, System.StringComparer.Ordinal).ToList();
            HeaderText.Text = mrn == null ? Strings.Format(nameof(Strings.CompareInvestigationsWindow_Msg_CompareInvestigationsHasNoMRN), specimen.AccessionNumber) : Strings.Format(nameof(Strings.CompareInvestigationsWindow_Msg_CompareInvestigationsMRN), mrn);
            var ticked = (preselect ?? new[] { specimen.AccessionNumber }
                    .Concat(all.Where(s => s.AccessionNumber != specimen.AccessionNumber).Take(1).Select(s => s.AccessionNumber)))
                .ToHashSet(System.StringComparer.Ordinal);
            _choices = all.Select(s => new Choice
            {
                Accession = s.AccessionNumber,
                Label = $"{s.AccessionNumber}  {TiterHistory.CollectionDate(s)}  {(s.HasFinalCall ? s.FinalAntibodies : "not confirmed")}",
                IsChecked = ticked.Contains(s.AccessionNumber),
            }).ToList();
            SpecimenList.ItemsSource = _choices;
            Refresh();
        }

        private void SelectionChanged(object sender, RoutedEventArgs e) => Refresh();

        /// <summary>Rebuilds the comparison from the ticked investigations.</summary>
        public void Refresh()
        {
            var chosen = _choices.Where(c => c.IsChecked).Select(c => c.Accession).ToList();
            CompareGrid.Columns.Clear();
            CompareGrid.ItemsSource = null;
            FindingsList.ItemsSource = null;
            Current = null;
            if (chosen.Count < InvestigationComparison.MinColumns || chosen.Count > InvestigationComparison.MaxColumns)
            {
                MessageText.Text = chosen.Count < InvestigationComparison.MinColumns
                    ? Strings.CompareInvestigationsWindow_Msg_TickLeastTwoInvestigations
                    : Strings.Format(nameof(Strings.CompareInvestigationsWindow_Msg_TickMostInvestigations), InvestigationComparison.MaxColumns);
                return;
            }
            Current = InvestigationComparison.ForAccessions(_db, chosen, _critical);
            MessageText.Text = Strings.Format(nameof(Strings.CompareInvestigationsWindow_Msg_InvestigationsOldestLeft), Current.Columns.Count);
            CompareGrid.Columns.Add(new DataGridTextColumn
            {
                Header = "", Binding = new Binding(nameof(ComparisonRow.Label)), Width = 150, FontWeight = FontWeights.SemiBold,
            });
            for (int i = 0; i < Current.Columns.Count; i++)
            {
                var style = new Style(typeof(TextBlock));
                style.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
                CompareGrid.Columns.Add(new DataGridTextColumn
                {
                    Header = Current.Columns[i].Accession,
                    Binding = new Binding($"Values[{i.ToString(CultureInfo.InvariantCulture)}]"),
                    Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                    ElementStyle = style,
                });
            }
            CompareGrid.ItemsSource = Current.Rows;
            FindingsList.ItemsSource = Current.Findings.Count == 0
                ? new[] { new ComparisonFinding(ComparisonFindingKind.NewAntibody, Strings.CompareInvestigationsWindow_Msg_NoNewLostAntibodyPhenotypeChange) }
                : Current.Findings;
        }

        private void CloseClick(object sender, RoutedEventArgs e) => Close();
    }
}

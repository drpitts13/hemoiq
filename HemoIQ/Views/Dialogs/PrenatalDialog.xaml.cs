using HemoIQ.Resources;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>Edits a specimen's prenatal record. The database validates and audits the save.</summary>
    public partial class PrenatalDialog : Window
    {
        /// <summary>Antigens offered for the partner's typing: those of the antibodies most often seen in pregnancy.</summary>
        public static readonly IReadOnlyList<string> PartnerAntigenList = new[]
        {
            "D", "C", "c", "E", "e", "K", "k", "Fya", "Fyb", "Jka", "Jkb", "M", "N", "S", "s", "Kpa",
        };

        private static readonly (string Label, string Status, string Zygosity)[] Choices =
        {
            (Strings.PrenatalDialog_Msg_NotTyped, "", ""),
            ("Negative", PartnerAntigenStatus.Negative, PartnerZygosity.Unknown),
            (Strings.PrenatalDialog_Msg_PositiveHeterozygous, PartnerAntigenStatus.Positive, PartnerZygosity.Heterozygous),
            (Strings.PrenatalDialog_Msg_PositiveHomozygous, PartnerAntigenStatus.Positive, PartnerZygosity.Homozygous),
            (Strings.PrenatalDialog_Msg_PositiveZygosityUnknown, PartnerAntigenStatus.Positive, PartnerZygosity.Unknown),
        };

        private static readonly (string Label, string Code)[] RhigChoices =
        {
            ("Unknown", RhigGiven.Unknown), ("No", RhigGiven.No), ("Yes", RhigGiven.Yes),
        };

        private readonly Dictionary<string, ComboBox> _partner = new(System.StringComparer.Ordinal);
        private readonly string _accession;

        public PrenatalRecord Result { get; private set; } = new();

        public PrenatalDialog(string accession, PrenatalRecord? existing)
        {
            InitializeComponent();
            _accession = accession;
            HeaderText.Text = Strings.Format(nameof(Strings.PrenatalDialog_Msg_PrenatalDetailsTheseFeedHDFNAssessment), accession);
            RhigGivenBox.ItemsSource = RhigChoices.Select(c => c.Label).ToList();
            foreach (var antigen in PartnerAntigenList)
            {
                var row = new DockPanel { Margin = new Thickness(0, 1, 12, 1) };
                row.Children.Add(new TextBlock { Text = antigen, Width = 40, VerticalAlignment = VerticalAlignment.Center });
                var box = new ComboBox { ItemsSource = Choices.Select(c => c.Label).ToList(), SelectedIndex = 0 };
                System.Windows.Automation.AutomationProperties.SetName(box, $"Partner {antigen}");
                row.Children.Add(box);
                PartnerGrid.Children.Add(row);
                _partner[antigen] = box;
            }
            var r = existing ?? new PrenatalRecord();
            WeeksBox.Text = r.GestationalWeeks?.ToString(CultureInfo.InvariantCulture) ?? "";
            DaysBox.Text = r.GestationalDays?.ToString(CultureInfo.InvariantCulture) ?? "";
            EddPicker.SelectedDate = ParseDay(r.EstimatedDeliveryDate);
            RhigGivenBox.SelectedIndex = System.Array.FindIndex(RhigChoices, c => c.Code == RhigGiven.Normalize(r.RhigGiven));
            RhigDatePicker.SelectedDate = ParseDay(r.RhigDate);
            NotesBox.Text = r.Notes ?? "";
            foreach (var p in r.PartnerAntigens)
            {
                if (!_partner.TryGetValue(p.Antigen, out var box)) continue;
                box.SelectedIndex = System.Array.FindIndex(Choices, c => c.Status == p.Status &&
                    (p.Status == PartnerAntigenStatus.Negative || c.Zygosity == p.Zygosity));
            }
        }

        private static System.DateTime? ParseDay(string? text) =>
            System.DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

        private static bool TryInt(string text, out int? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (!int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v)) return false;
            value = v;
            return true;
        }

        private void OkClick(object sender, RoutedEventArgs e)
        {
            if (!TryInt(WeeksBox.Text, out var weeks) || !TryInt(DaysBox.Text, out var days))
            {
                MessageBox.Show(Strings.PrenatalDialog_Msg_GestationalAgeWeeksDaysMustWhole, Strings.PrenatalDialog_Msg_PrenatalDetails,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var record = new PrenatalRecord
            {
                SpecimenId = _accession,
                GestationalWeeks = weeks,
                GestationalDays = days,
                EstimatedDeliveryDate = EddPicker.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                RhigGiven = RhigGivenBox.SelectedIndex >= 0 ? RhigChoices[RhigGivenBox.SelectedIndex].Code : RhigGiven.Unknown,
                RhigDate = RhigDatePicker.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Notes = NotesBox.Text,
                PartnerAntigens = _partner
                    .Where(kv => kv.Value.SelectedIndex > 0)
                    .Select(kv => new PartnerAntigen
                    {
                        Antigen = kv.Key,
                        Status = Choices[kv.Value.SelectedIndex].Status,
                        Zygosity = Choices[kv.Value.SelectedIndex].Zygosity,
                    }).ToList(),
            };
            try
            {
                Result = PrenatalAssessment.Validate(record, System.DateTime.Today);
            }
            catch (System.ArgumentException ex)
            {
                MessageBox.Show(ex.Message, Strings.PrenatalDialog_Msg_PrenatalDetails, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            DialogResult = true;
        }
    }
}

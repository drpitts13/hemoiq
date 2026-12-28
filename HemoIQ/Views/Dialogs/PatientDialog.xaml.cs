using HemoIQ.Resources;
using System;
using System.Linq;
using System.Windows;
using HemoIQ.Models;

namespace HemoIQ.Views.Dialogs
{
    public partial class PatientDialog : Window
    {
        public Patient Result { get; private set; } = new();

        public PatientDialog(string mrn, Patient? existing)
        {
            InitializeComponent();
            MrnBox.Text = mrn;
            DobPicker.DisplayDateEnd = DateTime.Today;
            TransplantDatePicker.DisplayDateEnd = DateTime.Today;
            SelectTransplant(existing?.HpcTransplant);
            SexBox.ItemsSource = Models.PatientSex.Options.Select(o => new { o.Code, o.Label }).ToList();
            SexBox.SelectedValuePath = "Code";
            SexBox.SelectedValue = Models.PatientSex.Normalize(existing?.Sex);
            if (existing == null) return;
            if (DateTime.TryParse(existing.HpcTransplantDate, out var td)) TransplantDatePicker.SelectedDate = td;
            NameBox.Text = existing.Name ?? "";
            if (DateTime.TryParse(existing.DateOfBirth, out var dob)) DobPicker.SelectedDate = dob;
            RequirementsBox.Text = existing.TransfusionRequirements ?? "";
            AntigenNegativeBox.Text = existing.AntigenNegative ?? "";
            CommentsBox.Text = existing.BloodBankComments ?? "";
        }

        private void SelectTransplant(string? value)
        {
            var code = Services.HpcTransplant.Normalize(value);
            foreach (System.Windows.Controls.ComboBoxItem item in TransplantBox.Items)
                if ((string)item.Tag == code) TransplantBox.SelectedItem = item;
        }

        private string SelectedTransplant =>
            (TransplantBox.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string ?? Services.HpcTransplant.None;

        private void TransplantChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (TransplantDatePicker == null) return;
            TransplantDatePicker.IsEnabled = SelectedTransplant != Services.HpcTransplant.None;
        }

        private static string? Clean(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        private void SaveClick(object sender, RoutedEventArgs e)
        {
            if (DobPicker.SelectedDate?.Date > DateTime.Today)
            {
                MessageBox.Show(Strings.PatientDialog_Msg_DateBirthCannotFuture, Strings.PatientDialog_Msg_Validation,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                DobPicker.Focus();
                return;
            }
            if (TransplantDatePicker.SelectedDate?.Date > DateTime.Today)
            {
                MessageBox.Show(Strings.PatientDialog_Msg_TransplantDateCannotFuture, Strings.PatientDialog_Msg_Validation,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                TransplantDatePicker.Focus();
                return;
            }
            var negative = Services.AntigenNegativeRequirement.Parse(AntigenNegativeBox.Text);
            if (negative.Unrecognized.Count > 0)
            {
                MessageBox.Show(Strings.Format(nameof(Strings.PatientDialog_Msg_NotRecognizedAntigenEnterAntigenCodes), string.Join(", ", negative.Unrecognized)),
                    Strings.PatientDialog_Msg_Validation, MessageBoxButton.OK, MessageBoxImage.Warning);
                AntigenNegativeBox.Focus();
                return;
            }
            Result = new Patient
            {
                Mrn = MrnBox.Text,
                Name = Clean(NameBox.Text),
                DateOfBirth = DobPicker.SelectedDate?.ToString("yyyy-MM-dd"),
                Sex = SexBox.SelectedValue as string ?? Models.PatientSex.Unknown,
                TransfusionRequirements = Clean(RequirementsBox.Text),
                AntigenNegative = negative.Canonical,
                BloodBankComments = Clean(CommentsBox.Text),
                HpcTransplant = SelectedTransplant,
                HpcTransplantDate = SelectedTransplant == Services.HpcTransplant.None
                    ? null : TransplantDatePicker.SelectedDate?.ToString("yyyy-MM-dd"),
            };
            DialogResult = true;
        }
    }
}

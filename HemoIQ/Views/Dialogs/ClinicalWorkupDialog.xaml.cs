using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// Clinical workup for one specimen (round 2 #11-15, #19, #20): warm-autoantibody plan and adsorbed
    /// aliquots, RhIG doses and anti-CD38 therapy, transfusion requirements, critical-result calls,
    /// and the eluate interpretation with the antibody history card. The database validates, checks
    /// permission and audits every change; this window only collects the entries.
    /// </summary>
    public partial class ClinicalWorkupDialog : Window
    {
        private readonly DatabaseService _db;
        private readonly LabSettings _settings;
        private readonly bool _canRecord;
        private Specimen _specimen;

        /// <summary>True when anything was recorded, so the caller can refresh.</summary>
        public bool Changed { get; private set; }

        private sealed record RunChoice(int? RunId, string Label);
        private sealed record ProductChoice(string Code, string Label);

        public ClinicalWorkupDialog(DatabaseService db, Specimen specimen, LabSettings settings, bool canRecord)
        {
            InitializeComponent();
            _db = db;
            _settings = settings;
            _canRecord = canRecord;
            _specimen = specimen;
            MethodBox.ItemsSource = new[] { AdsorptionMethod.Label(AdsorptionMethod.Allo), AdsorptionMethod.Label(AdsorptionMethod.Auto) };
            CountBox.ItemsSource = Enumerable.Range(1, 6).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();
            CountBox.SelectedIndex = 0;
            ProductBox.ItemsSource = SpecialProduct.All.Select(c => new ProductChoice(c, SpecialProduct.Label(c))).ToList();
            ProductBox.SelectedIndex = 0;
            RhigDatePicker.SelectedDate = DateTime.Today;
            Reload();
        }

        private bool HasMrn => PatientHistory.NormalizeMrn(_specimen.Mrn) != null;

        private void Reload()
        {
            _specimen = _db.GetSpecimen(_specimen.AccessionNumber) ?? _specimen;
            var s = _specimen;
            HeaderText.Text = $"{s.AccessionNumber} ({s.Type})" + (HasMrn ? $", MRN {s.Mrn}" : ", no MRN: patient-level records cannot be kept");

            var (plan, aliquots) = WarmAutoWorkup.ForSpecimen(_db, s, _settings);
            PlanText.Text = $"DAT: {plan.DatSummary}. Autocontrol: {plan.AutocontrolSummary}." + Environment.NewLine +
                            (plan.Applies
                                ? plan.Text
                                : "No warm-autoantibody picture (needs a positive IgG or polyspecific DAT with a reactive autocontrol or a panreactive untreated panel). " +
                                  "Adsorbed aliquots can still be recorded.");
            if (MethodBox.SelectedIndex < 0)
                MethodBox.SelectedIndex = plan.SuggestedMethod == AdsorptionMethod.Auto ? 1 : 0;
            AliquotGrid.ItemsSource = aliquots;
            var runs = _db.GetAllSpecimenRuns(s.AccessionNumber)
                .Select(r => new RunChoice(r.RunId, $"{r.PanelName} ({r.DisplayLabel})")).ToList();
            runs.Insert(0, new RunChoice(null, "(not yet tested)"));
            RunBox.ItemsSource = runs;
            RunBox.SelectedIndex = runs.Count > 1 ? runs.Count - 1 : 0;

            var medication = _db.GetPatientMedication(s.Mrn);
            AntiCd38Check.IsChecked = medication?.AntiCd38 == true;
            DrugBox.Text = medication?.Drug ?? string.Empty;
            LastDosePicker.SelectedDate = DateTime.TryParse(medication?.LastDoseDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var ld) ? ld : null;
            Cd38Note.Text = AntiCd38Interference.Note(medication, untreatedPanreactive: false,
                hasDttRun: _db.GetAllSpecimenRuns(s.AccessionNumber).Any(r => r.CellTreatment == CellTreatment.DTT))
                ?? "Record anti-CD38 therapy so analysis recommends DTT-treated cells and K− units when the panel is panreactive.";

            var doses = _db.GetRhigDoses(s.Mrn);
            RhigGrid.ItemsSource = doses;
            var antiD = FinalAntibodyParser.Split(s.FinalAntibodies).Any(a => RuleoutPolicy.SameAntibody(a, "anti-D")) ||
                        _db.GetSpecimenAntibodies(s.AccessionNumber).Any(a => RuleoutPolicy.SameAntibody(a.Antibody, "anti-D"));
            PassiveText.Text = PassiveAntiDAssessment.Note(s, doses,
                                   HasMrn ? _db.GetTiterResultsByMrn(s.Mrn!) : _db.GetTiterResults(s.AccessionNumber),
                                   antiD, _settings.RhigPassiveWindowDays)
                               ?? (antiD ? "Anti-D is suspected or confirmed; no RhIG dose within the passive window is recorded." : "Anti-D is not suspected or confirmed on this specimen.");

            RequirementGrid.ItemsSource = TransfusionRequirementList.For(_db, s, _settings);
            CallStatusText.Text = CriticalResultCalls.Status(_db, _db, s, _settings);
            CallGrid.ItemsSource = _db.GetCriticalResultCalls(s.AccessionNumber);
            if (string.IsNullOrWhiteSpace(CallAntibodiesBox.Text))
                CallAntibodiesBox.Text = string.Join(", ", CriticalResultCalls.Uncalled(
                    CriticalResultCalls.NewSignificantAntibodies(_db, s, _settings), _db.GetCriticalResultCalls(s.AccessionNumber)));

            var lines = new List<string> { "ANTIBODY HISTORY (all of the patient's specimens)" };
            var history = AntibodyHistoryCard.For(_db, s, _settings.EvanescentAntigenList());
            lines.AddRange(history.Count == 0 ? new[] { "  No antibody confirmed for this patient." } : history.Select(h => "  " + h.Display));
            lines.Add(string.Empty);
            lines.Add("ELUATE INTERPRETATION");
            var eluates = EluateInterpretation.ForSpecimen(_db, s, _settings);
            lines.AddRange(eluates.Count == 0 ? new[] { "  No eluate is linked to this specimen." } : eluates.Select(e => $"  [{e.Category}] {e.Evidence}"));
            if (SpecimenAgeCheck.Warning(s, _settings, DateTime.Now) is string age)
            {
                lines.Add(string.Empty);
                lines.Add("SPECIMEN AGE");
                lines.Add("  " + age);
            }
            EluateHistoryText.Text = string.Join(Environment.NewLine, lines);

            var patientOk = _canRecord && HasMrn;
            AddAliquotButton.IsEnabled = DeleteAliquotButton.IsEnabled = _canRecord && !s.IsCancelled;
            SaveMedicationButton.IsEnabled = AddRhigButton.IsEnabled = DeleteRhigButton.IsEnabled = patientOk;
            AddProductButton.IsEnabled = RemoveProductButton.IsEnabled = patientOk;
            AddCallButton.IsEnabled = _canRecord;
        }

        private bool Try(string what, Action action, string done)
        {
            try
            {
                action();
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, what, MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            Changed = true;
            StatusText.Text = done;
            Reload();
            return true;
        }

        private string? AskReason(string prompt)
        {
            var dlg = new ReasonDialog(prompt) { Owner = this };
            return dlg.ShowDialog() == true ? dlg.Reason : null;
        }

        private void AddAliquotClick(object sender, RoutedEventArgs e)
        {
            var aliquot = new AdsorptionAliquot
            {
                SpecimenId = _specimen.AccessionNumber,
                Method = MethodBox.SelectedIndex == 1 ? AdsorptionMethod.Auto : AdsorptionMethod.Allo,
                AdsorbingCells = CellsBox.Text,
                AdsorbingAntigens = AntigensBox.Text,
                Adsorptions = CountBox.SelectedIndex + 1,
                RunId = (RunBox.SelectedItem as RunChoice)?.RunId,
            };
            if (Try("Adsorbed aliquot", () => _db.AddAdsorptionAliquot(aliquot), $"Aliquot recorded on {_specimen.AccessionNumber}."))
            {
                CellsBox.Clear();
                AntigensBox.Clear();
            }
        }

        private void DeleteAliquotClick(object sender, RoutedEventArgs e)
        {
            if (AliquotGrid.SelectedItem is not AliquotEvaluation a) return;
            if (AskReason($"Delete the {a.Aliquot.MethodDisplay.ToLowerInvariant()} aliquot ({a.Aliquot.AdsorbingCells})? Give the reason.") is not string reason) return;
            Try("Adsorbed aliquot", () => _db.DeleteAdsorptionAliquot(a.Aliquot.Id, reason), "Aliquot record deleted.");
        }

        private void SaveMedicationClick(object sender, RoutedEventArgs e)
        {
            var medication = new PatientMedication
            {
                Mrn = _specimen.Mrn ?? string.Empty,
                AntiCd38 = AntiCd38Check.IsChecked == true,
                Drug = DrugBox.Text,
                LastDoseDate = LastDosePicker.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            };
            Try("Anti-CD38 therapy", () => _db.SavePatientMedication(medication), "Medication saved for the patient.");
        }

        private void AddRhigClick(object sender, RoutedEventArgs e)
        {
            int? ug = null;
            var text = RhigDoseBox.Text.Trim();
            if (text.Length > 0)
            {
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                {
                    MessageBox.Show(this, "Enter the dose as a whole number of micrograms (for example 300), or leave it blank.", "RhIG dose",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                ug = v;
            }
            var dose = new RhigDose
            {
                Mrn = _specimen.Mrn ?? string.Empty,
                SpecimenId = _specimen.AccessionNumber,
                DoseDate = RhigDatePicker.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
                DoseMicrograms = ug,
                Notes = RhigNotesBox.Text,
            };
            if (Try("RhIG dose", () => _db.AddRhigDose(dose), "RhIG dose recorded for the patient."))
            {
                RhigDoseBox.Clear();
                RhigNotesBox.Clear();
            }
        }

        private void DeleteRhigClick(object sender, RoutedEventArgs e)
        {
            if (RhigGrid.SelectedItem is not RhigDose d) return;
            if (AskReason($"Delete the RhIG dose of {d.DoseDate}? Give the reason.") is not string reason) return;
            Try("RhIG dose", () => _db.DeleteRhigDose(d.Id, reason), "RhIG dose deleted.");
        }

        private void AddProductClick(object sender, RoutedEventArgs e)
        {
            if (ProductBox.SelectedItem is not ProductChoice choice) return;
            var requirement = new SpecialProductRequirement { Mrn = _specimen.Mrn ?? string.Empty, Product = choice.Code, Detail = ProductDetailBox.Text };
            if (Try("Special product", () => _db.AddSpecialProductRequirement(requirement), $"{choice.Label} added for the patient."))
                ProductDetailBox.Clear();
        }

        private void RemoveProductClick(object sender, RoutedEventArgs e)
        {
            if (RequirementGrid.SelectedItem is not TransfusionRequirementItem { Kind: "special" } item)
            {
                MessageBox.Show(this, "Select a special product row to remove. Antigen-negative requirements derived from confirmed antibodies stay; " +
                                      "manual antigen-negative entries are edited on the patient record.", "Remove requirement",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var match = _db.GetSpecialProductRequirements(_specimen.Mrn).FirstOrDefault(r => r.Display == item.Requirement);
            if (match == null) return;
            if (AskReason($"Remove the requirement {match.Display}? Give the reason.") is not string reason) return;
            Try("Special product", () => _db.RemoveSpecialProductRequirement(match.Id, reason), "Requirement removed.");
        }

        private void AddCallClick(object sender, RoutedEventArgs e)
        {
            var call = new CriticalResultCall
            {
                SpecimenId = _specimen.AccessionNumber,
                Antibodies = CallAntibodiesBox.Text,
                NotifiedPerson = CallPersonBox.Text,
                CalledAt = CallTimeBox.Text,
                ReadBack = ReadBackCheck.IsChecked == true,
                Notes = CallNotesBox.Text,
            };
            if (Try("Critical-result call", () => _db.AddCriticalResultCall(call), "Call recorded."))
            {
                CallPersonBox.Clear();
                CallTimeBox.Clear();
                CallNotesBox.Clear();
                ReadBackCheck.IsChecked = false;
                CallAntibodiesBox.Clear();
                Reload();
            }
        }
    }
}

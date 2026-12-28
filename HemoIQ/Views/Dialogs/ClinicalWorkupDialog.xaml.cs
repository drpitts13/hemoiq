using HemoIQ.Resources;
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
            HeaderText.Text = $"{s.AccessionNumber} ({s.Type})" + (HasMrn ? Strings.Format(nameof(Strings.ClinicalWorkupDialog_Msg_MRN), s.Mrn) : Strings.ClinicalWorkupDialog_Msg_NoMRNPatientLevelRecordsCannot);

            var (plan, aliquots) = WarmAutoWorkup.ForSpecimen(_db, s, _settings);
            PlanText.Text = Strings.Format(nameof(Strings.ClinicalWorkupDialog_Msg_DATAutocontrol), plan.DatSummary, plan.AutocontrolSummary) + Environment.NewLine +
                            (plan.Applies
                                ? plan.Text
                                : Strings.ClinicalWorkupDialog_Msg_NoWarmAutoantibodyPictureNeedsPositive);
            if (MethodBox.SelectedIndex < 0)
                MethodBox.SelectedIndex = plan.SuggestedMethod == AdsorptionMethod.Auto ? 1 : 0;
            AliquotGrid.ItemsSource = aliquots;
            var runs = _db.GetAllSpecimenRuns(s.AccessionNumber)
                .Select(r => new RunChoice(r.RunId, $"{r.PanelName} ({r.DisplayLabel})")).ToList();
            runs.Insert(0, new RunChoice(null, Strings.ClinicalWorkupDialog_Msg_NotYetTested));
            RunBox.ItemsSource = runs;
            RunBox.SelectedIndex = runs.Count > 1 ? runs.Count - 1 : 0;

            var medication = _db.GetPatientMedication(s.Mrn);
            AntiCd38Check.IsChecked = medication?.AntiCd38 == true;
            DrugBox.Text = medication?.Drug ?? string.Empty;
            LastDosePicker.SelectedDate = DateTime.TryParse(medication?.LastDoseDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var ld) ? ld : null;
            Cd38Note.Text = AntiCd38Interference.Note(medication, untreatedPanreactive: false,
                hasDttRun: _db.GetAllSpecimenRuns(s.AccessionNumber).Any(r => r.CellTreatment == CellTreatment.DTT))
                ?? Strings.ClinicalWorkupDialog_Msg_RecordAntiCD38TherapySoAnalysis;

            var doses = _db.GetRhigDoses(s.Mrn);
            RhigGrid.ItemsSource = doses;
            var antiD = FinalAntibodyParser.Split(s.FinalAntibodies).Any(a => RuleoutPolicy.SameAntibody(a, "anti-D")) ||
                        _db.GetSpecimenAntibodies(s.AccessionNumber).Any(a => RuleoutPolicy.SameAntibody(a.Antibody, "anti-D"));
            PassiveText.Text = PassiveAntiDAssessment.Note(s, doses,
                                   HasMrn ? _db.GetTiterResultsByMrn(s.Mrn!) : _db.GetTiterResults(s.AccessionNumber),
                                   antiD, _settings.RhigPassiveWindowDays)
                               ?? (antiD ? Strings.ClinicalWorkupDialog_Msg_AntiDSuspectedConfirmedNoRhIG : Strings.ClinicalWorkupDialog_Msg_AntiDNotSuspectedConfirmedSpecimen);

            RequirementGrid.ItemsSource = TransfusionRequirementList.For(_db, s, _settings);
            CallStatusText.Text = CriticalResultCalls.Status(_db, _db, s, _settings);
            CallGrid.ItemsSource = _db.GetCriticalResultCalls(s.AccessionNumber);
            if (string.IsNullOrWhiteSpace(CallAntibodiesBox.Text))
                CallAntibodiesBox.Text = string.Join(", ", CriticalResultCalls.Uncalled(
                    CriticalResultCalls.NewSignificantAntibodies(_db, s, _settings), _db.GetCriticalResultCalls(s.AccessionNumber)));

            var lines = new List<string> { Strings.ClinicalWorkupDialog_Msg_ANTIBODYHISTORYAllPatientSSpecimens };
            var history = AntibodyHistoryCard.For(_db, s, _settings.EvanescentAntigenList());
            lines.AddRange(history.Count == 0 ? new[] { Strings.ClinicalWorkupDialog_Msg_NoAntibodyConfirmedPatient } : history.Select(h => "  " + h.Display));
            lines.Add(string.Empty);
            lines.Add(Strings.ClinicalWorkupDialog_Msg_ELUATEINTERPRETATION);
            var eluates = EluateInterpretation.ForSpecimen(_db, s, _settings);
            lines.AddRange(eluates.Count == 0 ? new[] { Strings.ClinicalWorkupDialog_Msg_NoEluateLinkedSpecimen } : eluates.Select(e => $"  [{e.Category}] {e.Evidence}"));
            if (SpecimenAgeCheck.Warning(s, _settings, DateTime.Now) is string age)
            {
                lines.Add(string.Empty);
                lines.Add(Strings.ClinicalWorkupDialog_Msg_SPECIMENAGE);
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
            if (Try(Strings.ClinicalWorkupDialog_Msg_AdsorbedAliquot, () => _db.AddAdsorptionAliquot(aliquot), Strings.Format(nameof(Strings.ClinicalWorkupDialog_Msg_AliquotRecorded), _specimen.AccessionNumber)))
            {
                CellsBox.Clear();
                AntigensBox.Clear();
            }
        }

        private void DeleteAliquotClick(object sender, RoutedEventArgs e)
        {
            if (AliquotGrid.SelectedItem is not AliquotEvaluation a) return;
            if (AskReason(Strings.Format(nameof(Strings.ClinicalWorkupDialog_Msg_DeleteAliquotGiveReason), a.Aliquot.MethodDisplay.ToLowerInvariant(), a.Aliquot.AdsorbingCells)) is not string reason) return;
            Try(Strings.ClinicalWorkupDialog_Msg_AdsorbedAliquot, () => _db.DeleteAdsorptionAliquot(a.Aliquot.Id, reason), Strings.ClinicalWorkupDialog_Msg_AliquotRecordDeleted);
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
            Try(Strings.ClinicalWorkupDialog_Msg_AntiCD38Therapy, () => _db.SavePatientMedication(medication), Strings.ClinicalWorkupDialog_Msg_MedicationSavedPatient);
        }

        private void AddRhigClick(object sender, RoutedEventArgs e)
        {
            int? ug = null;
            var text = RhigDoseBox.Text.Trim();
            if (text.Length > 0)
            {
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                {
                    MessageBox.Show(this, Strings.ClinicalWorkupDialog_Msg_EnterDoseWholeNumberMicrogramsExample, Strings.ClinicalWorkupDialog_Msg_RhIGDose,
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
            if (Try(Strings.ClinicalWorkupDialog_Msg_RhIGDose, () => _db.AddRhigDose(dose), Strings.ClinicalWorkupDialog_Msg_RhIGDoseRecordedPatient))
            {
                RhigDoseBox.Clear();
                RhigNotesBox.Clear();
            }
        }

        private void DeleteRhigClick(object sender, RoutedEventArgs e)
        {
            if (RhigGrid.SelectedItem is not RhigDose d) return;
            if (AskReason(Strings.Format(nameof(Strings.ClinicalWorkupDialog_Msg_DeleteRhIGDoseGiveReason), d.DoseDate)) is not string reason) return;
            Try(Strings.ClinicalWorkupDialog_Msg_RhIGDose, () => _db.DeleteRhigDose(d.Id, reason), Strings.ClinicalWorkupDialog_Msg_RhIGDoseDeleted);
        }

        private void AddProductClick(object sender, RoutedEventArgs e)
        {
            if (ProductBox.SelectedItem is not ProductChoice choice) return;
            var requirement = new SpecialProductRequirement { Mrn = _specimen.Mrn ?? string.Empty, Product = choice.Code, Detail = ProductDetailBox.Text };
            if (Try(Strings.ClinicalWorkupDialog_Msg_SpecialProduct, () => _db.AddSpecialProductRequirement(requirement), Strings.Format(nameof(Strings.ClinicalWorkupDialog_Msg_AddedPatient), choice.Label)))
                ProductDetailBox.Clear();
        }

        private void RemoveProductClick(object sender, RoutedEventArgs e)
        {
            if (RequirementGrid.SelectedItem is not TransfusionRequirementItem { Kind: "special" } item)
            {
                MessageBox.Show(this, Strings.ClinicalWorkupDialog_Msg_SelectSpecialProductRowRemoveAntigen, Strings.ClinicalWorkupDialog_Msg_RemoveRequirement,
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var match = _db.GetSpecialProductRequirements(_specimen.Mrn).FirstOrDefault(r => r.Display == item.Requirement);
            if (match == null) return;
            if (AskReason(Strings.Format(nameof(Strings.ClinicalWorkupDialog_Msg_RemoveRequirementGiveReason), match.Display)) is not string reason) return;
            Try(Strings.ClinicalWorkupDialog_Msg_SpecialProduct, () => _db.RemoveSpecialProductRequirement(match.Id, reason), Strings.ClinicalWorkupDialog_Msg_RequirementRemoved);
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
            if (Try(Strings.ClinicalWorkupDialog_Msg_CriticalResultCall, () => _db.AddCriticalResultCall(call), Strings.ClinicalWorkupDialog_Msg_CallRecorded))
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

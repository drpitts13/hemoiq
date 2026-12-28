using HemoIQ.Resources;
using System.Windows;
using HemoIQ.Services;

namespace HemoIQ.Views.Dialogs
{
    /// <summary>
    /// Tools > Antigen-Negative Unit Calculator, also opened from the Analysis tab with the confirmed
    /// identification filled in. The arithmetic is <see cref="AntigenNegativeUnitCalculator"/>.
    /// </summary>
    public partial class AntigenNegativeCalculatorDialog : Window
    {
        public AntigenNegativeCalculatorDialog(string? antibodies = null)
        {
            InitializeComponent();
            AntibodiesBox.Text = antibodies ?? "";
            if (!string.IsNullOrWhiteSpace(antibodies)) Calculate();
        }

        public string ResultText => ResultBox.Text;

        private void CalculateClick(object sender, RoutedEventArgs e) => Calculate();

        private void Calculate()
        {
            if (!int.TryParse(UnitsBox.Text.Trim(), out var units) || units < 1 || units > 100)
            {
                ResultBox.Text = Strings.AntigenNegativeCalculatorDialog_Msg_CompatibleUnitsNeededMustWholeNumber;
                return;
            }
            ResultBox.Text = AntigenNegativeUnitCalculator.Report(AntibodiesBox.Text, units);
        }
    }
}

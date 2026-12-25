using System.Windows.Controls;
using System.Windows.Input;
using HemoIQ.ViewModels;

namespace HemoIQ.Views
{
    public partial class AnalysisView : UserControl
    {
        public AnalysisView()
        {
            InitializeComponent();
        }

        private void SuspectedGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (DataContext is AnalysisViewModel vm && vm.AddSelectedToFinalIdCommand.CanExecute(null))
                vm.AddSelectedToFinalIdCommand.Execute(null);
        }

        private void AntigenNegativeUnits_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            var antibodies = (DataContext as AnalysisViewModel)?.FinalId.FinalAntibodiesText;
            var dlg = new Dialogs.AntigenNegativeCalculatorDialog(antibodies)
            {
                Owner = System.Windows.Window.GetWindow(this),
            };
            dlg.ShowDialog();
        }
    }
}

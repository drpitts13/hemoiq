using System.Windows.Controls;
using System.Windows.Input;
using HemoIQ.ViewModels;

namespace HemoIQ.Views
{
    public partial class HomeView : UserControl
    {
        public HomeView()
        {
            InitializeComponent();
        }

        private void RecentSpecimens_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (DataContext is HomeViewModel vm && vm.SelectedSpecimen != null)
                vm.OpenSpecimenCommand.Execute(vm.SelectedSpecimen);
        }
    }
}

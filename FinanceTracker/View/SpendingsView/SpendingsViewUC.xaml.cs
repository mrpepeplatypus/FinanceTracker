using FinanceTracker.ViewModel;
using System.Windows.Controls;

namespace FinanceTracker.View.SpendingsView
{
    public partial class SpendingsViewUC : UserControl
    {
        public SpendingsViewUC()
        {
            InitializeComponent();
            DataContext = new SpendingsListVM();
        }
    }
}

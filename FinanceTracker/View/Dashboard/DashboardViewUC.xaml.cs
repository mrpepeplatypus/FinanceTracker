using System.Windows;
using System.Windows.Controls;
using FinanceTracker.ViewModel;

namespace FinanceTracker.View.Dashboard;

public partial class DashboardViewUC : UserControl
{
    public DashboardViewUC()
    {
        InitializeComponent();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is DashboardViewModel vm)
        {
            await vm.LoadCommand.ExecuteAsync(null);
        }
    }
}

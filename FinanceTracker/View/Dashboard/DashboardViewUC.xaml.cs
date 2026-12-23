using System.Windows;
using System.Windows.Controls;
using FinanceTracker.Localization;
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
        if (DataContext is not DashboardViewModel vm)
        {
            return;
        }

        try
        {
            await vm.LoadCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            vm.StatusMessage = LocalizationService.Current.Format(LocalizationKeys.OverviewLoadError, ex.Message);
        }
    }
}

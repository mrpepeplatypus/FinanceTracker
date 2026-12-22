using System.Windows;
using System.Windows.Controls;
using FinanceTracker.ViewModel;

namespace FinanceTracker.View.InvestmentsView;

public partial class InvestmentsViewUC : UserControl
{
    public InvestmentsViewUC()
    {
        InitializeComponent();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not InvestmentsViewModel vm)
        {
            return;
        }

        try
        {
            await vm.EnsureLoadedCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            vm.StatusMessage = $"Failed to load portfolio: {ex.Message}";
        }
    }
}

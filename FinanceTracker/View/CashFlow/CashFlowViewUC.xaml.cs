using System.Windows;
using System.Windows.Controls;
using FinanceTracker.ViewModel;

namespace FinanceTracker.View.CashFlow;

public partial class CashFlowViewUC : UserControl
{
    public CashFlowViewUC()
    {
        InitializeComponent();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is CashFlowViewModel vm)
        {
            await vm.EnsureLoadedCommand.ExecuteAsync(null);
        }
    }
}

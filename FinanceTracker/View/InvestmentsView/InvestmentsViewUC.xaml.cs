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
        if (DataContext is InvestmentsViewModel vm)
        {
            await vm.EnsureLoadedCommand.ExecuteAsync(null);
        }
    }
}

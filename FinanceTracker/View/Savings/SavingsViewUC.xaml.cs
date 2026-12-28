using System.Windows;
using System.Windows.Controls;
using FinanceTracker.ViewModel;

namespace FinanceTracker.View.Savings;

public partial class SavingsViewUC : UserControl
{
    public SavingsViewUC()
    {
        InitializeComponent();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is SavingsViewModel vm)
        {
            await vm.EnsureLoadedCommand.ExecuteAsync(null);
        }
    }
}

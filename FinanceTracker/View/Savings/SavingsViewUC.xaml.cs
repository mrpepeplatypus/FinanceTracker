using System.Windows;
using System.Windows.Controls;
using FinanceTracker.Localization;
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
        if (DataContext is not SavingsViewModel vm)
        {
            return;
        }

        try
        {
            await vm.EnsureLoadedCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            vm.StatusMessage = LocalizationService.Current.Format(LocalizationKeys.SavingsStatusLoadFailed, ex.Message);
        }
    }
}


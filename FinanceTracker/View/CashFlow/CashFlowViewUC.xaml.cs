using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using FinanceTracker.Localization;
using FinanceTracker.Model;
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
        if (DataContext is not CashFlowViewModel vm)
        {
            return;
        }

        try
        {
            await vm.EnsureLoadedCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            vm.StatusMessage = LocalizationService.Current.Format(LocalizationKeys.CashFlowLoadError, ex.Message);
        }
    }

    private async void OnCategoryNameLostFocus(object sender, RoutedEventArgs e)
    {
        if (DataContext is CashFlowViewModel vm)
        {
            await vm.CommitChangesCommand.ExecuteAsync(null);
        }
    }

    private async void OnCategoryNameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox textBox)
        {
            return;
        }

        BindingOperations.GetBindingExpression(textBox, TextBox.TextProperty)?.UpdateSource();
        if (DataContext is CashFlowViewModel vm)
        {
            await vm.CommitChangesCommand.ExecuteAsync(null);
        }

        Keyboard.ClearFocus();
    }

    private async void OnAmountKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter ||
            sender is not FrameworkElement { DataContext: CashFlowEntryModel entry } ||
            DataContext is not CashFlowViewModel vm)
        {
            return;
        }

        await vm.AddValueCommand.ExecuteAsync(entry);
    }
}


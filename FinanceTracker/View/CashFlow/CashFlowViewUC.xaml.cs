using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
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
}

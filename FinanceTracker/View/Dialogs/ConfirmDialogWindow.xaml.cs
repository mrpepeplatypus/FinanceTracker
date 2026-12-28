using System.Windows;
using System.Windows.Interop;
using FinanceTracker.ViewModel;

namespace FinanceTracker.View.Dialogs;

public partial class ConfirmDialogWindow : Window
{
    public ConfirmDialogWindow(string title, string message)
        : this(new ConfirmDialogViewModel(title, message))
    {
    }

    public ConfirmDialogWindow(ConfirmDialogViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.RequestClose += ApplyCloseResult;
    }

    private void ApplyCloseResult(bool confirmed)
    {
        if (!ComponentDispatcher.IsThreadModal)
        {
            Close();
            return;
        }

        try
        {
            DialogResult = confirmed;
        }
        catch (InvalidOperationException)
        {
            Close();
        }
    }
}

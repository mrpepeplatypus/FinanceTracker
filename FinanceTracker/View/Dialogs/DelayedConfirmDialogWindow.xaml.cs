using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using FinanceTracker.ViewModel;

namespace FinanceTracker.View.Dialogs;

public partial class DelayedConfirmDialogWindow : Window
{
    private readonly DispatcherTimer _timer;

    public DelayedConfirmDialogWindow(DelayedConfirmDialogViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        viewModel.RequestClose += ApplyCloseResult;

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timer.Tick += (_, _) =>
        {
            viewModel.Tick();
            if (viewModel.CanConfirm)
            {
                _timer.Stop();
            }
        };

        Loaded += (_, _) =>
        {
            if (!viewModel.CanConfirm)
            {
                _timer.Start();
            }
        };

        Closed += (_, _) => _timer.Stop();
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


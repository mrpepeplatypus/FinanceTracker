using System.Windows;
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

        viewModel.RequestClose += confirmed => DialogResult = confirmed;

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
}


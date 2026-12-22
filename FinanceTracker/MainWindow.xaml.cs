using System.Windows;
using FinanceTracker.ViewModel;

namespace FinanceTracker;

public partial class MainWindow : Window
{
    public MainWindow(MainWindowVM viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
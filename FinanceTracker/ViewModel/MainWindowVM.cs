using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace FinanceTracker.ViewModel
{
    public class MainWindowVM : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private object? _currentView;

        public object? CurrentView
        {
            get => _currentView;
            set
            {
                if (!ReferenceEquals(_currentView, value))
                {
                    _currentView = value;
                    OnPropertyChanged();
                }
            }
        }

        public ICommand ShowIncomesCommand { get; }
        public ICommand ShowSpendingsCommand { get; }
        public ICommand ShowInvestmentsCommand { get; }

        public MainWindowVM()
        {
            // Fresh VM instances avoid reparenting LiveCharts PieSeries elements across views.
            ShowIncomesCommand = new RelayCommand(() => CurrentView = new IncomeListVM());
            ShowSpendingsCommand = new RelayCommand(() => CurrentView = new SpendingsListVM());
            ShowInvestmentsCommand = new RelayCommand(() => CurrentView = new InvestmentsListVM());
        }

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}

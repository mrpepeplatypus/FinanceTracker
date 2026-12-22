using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FinanceTracker.ViewModel;

public partial class MainWindowVM : ObservableObject
{
    private readonly IncomeListVM _incomesVm;
    private readonly SpendingsListVM _spendingsVm;
    private readonly InvestmentsViewModel _investmentsVm;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIncomesActive))]
    [NotifyPropertyChangedFor(nameof(IsSpendingsActive))]
    [NotifyPropertyChangedFor(nameof(IsInvestmentsActive))]
    private object? _currentView;

    public bool IsIncomesActive => ReferenceEquals(CurrentView, _incomesVm);
    public bool IsSpendingsActive => ReferenceEquals(CurrentView, _spendingsVm);
    public bool IsInvestmentsActive => ReferenceEquals(CurrentView, _investmentsVm);

    public MainWindowVM(
        IncomeListVM incomesVm,
        SpendingsListVM spendingsVm,
        InvestmentsViewModel investmentsVm)
    {
        _incomesVm = incomesVm;
        _spendingsVm = spendingsVm;
        _investmentsVm = investmentsVm;
    }

    [RelayCommand]
    private void ShowIncomes() => CurrentView = _incomesVm;

    [RelayCommand]
    private void ShowSpendings() => CurrentView = _spendingsVm;

    [RelayCommand]
    private void ShowInvestments() => CurrentView = _investmentsVm;
}

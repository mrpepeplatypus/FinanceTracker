using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceTracker.Core.Data;

namespace FinanceTracker.ViewModel;

public partial class MainWindowVM : ObservableObject
{
    private readonly DashboardViewModel _dashboardVm;
    private readonly IncomeListVM _incomesVm;
    private readonly SpendingsListVM _spendingsVm;
    private readonly SavingsViewModel _savingsVm;
    private readonly InvestmentsViewModel _investmentsVm;
    private readonly SettingsViewModel _settingsVm;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDashboardActive))]
    [NotifyPropertyChangedFor(nameof(IsIncomesActive))]
    [NotifyPropertyChangedFor(nameof(IsSpendingsActive))]
    [NotifyPropertyChangedFor(nameof(IsSavingsActive))]
    [NotifyPropertyChangedFor(nameof(IsInvestmentsActive))]
    [NotifyPropertyChangedFor(nameof(IsSettingsActive))]
    private object? _currentView;

    [ObservableProperty]
    private bool _isSidebarCollapsed;

    public bool IsDashboardActive => ReferenceEquals(CurrentView, _dashboardVm);
    public bool IsIncomesActive => ReferenceEquals(CurrentView, _incomesVm);
    public bool IsSpendingsActive => ReferenceEquals(CurrentView, _spendingsVm);
    public bool IsSavingsActive => ReferenceEquals(CurrentView, _savingsVm);
    public bool IsInvestmentsActive => ReferenceEquals(CurrentView, _investmentsVm);
    public bool IsSettingsActive => ReferenceEquals(CurrentView, _settingsVm);

    public MainWindowVM(
        DashboardViewModel dashboardVm,
        IncomeListVM incomesVm,
        SpendingsListVM spendingsVm,
        SavingsViewModel savingsVm,
        InvestmentsViewModel investmentsVm,
        SettingsViewModel settingsVm,
        IAppDataResetService? dataResetService = null)
    {
        _dashboardVm = dashboardVm;
        _incomesVm = incomesVm;
        _spendingsVm = spendingsVm;
        _savingsVm = savingsVm;
        _investmentsVm = investmentsVm;
        _settingsVm = settingsVm;
        _currentView = _dashboardVm;

        if (dataResetService is not null)
        {
            dataResetService.DataCleared += OnDataCleared;
        }
    }

    private void OnDataCleared(object? sender, EventArgs e)
    {
        _dashboardVm.ClearInMemoryData();
        _incomesVm.ClearInMemoryData();
        _spendingsVm.ClearInMemoryData();
        _savingsVm.ClearInMemoryData();
        _investmentsVm.ClearInMemoryData();
    }

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

    [RelayCommand]
    private void ShowDashboard() => CurrentView = _dashboardVm;

    [RelayCommand]
    private void ShowIncomes() => CurrentView = _incomesVm;

    [RelayCommand]
    private void ShowSpendings() => CurrentView = _spendingsVm;

    [RelayCommand]
    private void ShowSavings() => CurrentView = _savingsVm;

    [RelayCommand]
    private void ShowInvestments() => CurrentView = _investmentsVm;

    [RelayCommand]
    private void ShowSettings() => CurrentView = _settingsVm;
}

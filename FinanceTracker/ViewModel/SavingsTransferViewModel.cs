using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceTracker.Core.Domain;
using FinanceTracker.Currency;
using FinanceTracker.Localization;
using FinanceTracker.Services;

namespace FinanceTracker.ViewModel;

public partial class SavingsTransferViewModel : ObservableObject, IDisposable
{
    private readonly ILocalizationService _localization;
    private readonly ICurrencyService _currency;
    private bool _disposed;

    public IReadOnlyList<SavingsTxType> AvailableTypes { get; } = Enum.GetValues<SavingsTxType>();
    public IReadOnlyList<SavingsTransferTargetOption> TargetOptions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DialogTitle))]
    [NotifyPropertyChangedFor(nameof(IsWithdrawal))]
    private SavingsTxType _type;

    [ObservableProperty]
    private DateTime? _date;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AvailableBalanceHint))]
    private SavingsTransferTargetOption _selectedTarget;

    [ObservableProperty]
    private string _amountText = string.Empty;

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorMessage = string.Empty;

    public bool IsWithdrawal => Type == SavingsTxType.Withdrawal;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public string DialogTitle => _localization.GetString(
        IsWithdrawal
            ? LocalizationKeys.SavingsTransferDialogWithdrawTitle
            : LocalizationKeys.SavingsTransferDialogDepositTitle);

    public string AmountLabel => _localization.Format(
        LocalizationKeys.SavingsTransferDialogAmountLabel,
        _currency.Code);

    public string AvailableBalanceHint => _localization.Format(
        LocalizationKeys.SavingsTransferDialogAvailableHint,
        _currency.FormatAmount(SelectedTarget.AvailableBalance, _localization.CurrentCulture));

    public SavingsTransaction? Result { get; private set; }

    public event Action<bool>? RequestClose;

    public SavingsTransferViewModel(
        SavingsTxType initialType,
        IReadOnlyList<SavingsTransferTargetOption> targetOptions,
        int? preselectedGoalId = null,
        ILocalizationService? localization = null,
        Func<DateOnly>? todayProvider = null,
        ICurrencyService? currency = null)
    {
        if (targetOptions.Count == 0)
        {
            throw new ArgumentException("At least one goal option is required.", nameof(targetOptions));
        }

        _localization = localization ?? LocalizationService.Current;
        _currency = currency ?? CurrencyService.Current;
        _localization.LanguageChanged += OnLanguageChanged;
        _currency.CurrencyChanged += OnCurrencyChanged;

        TargetOptions = targetOptions;
        _type = initialType;

        DateOnly today = todayProvider?.Invoke() ?? DateOnly.FromDateTime(DateTime.Today);
        _date = today.ToDateTime(TimeOnly.MinValue);

        _selectedTarget = preselectedGoalId.HasValue
            ? targetOptions.FirstOrDefault(t => t.GoalId == preselectedGoalId.Value) ?? targetOptions[0]
            : targetOptions[0];
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(DialogTitle));
        OnPropertyChanged(nameof(AmountLabel));
        OnPropertyChanged(nameof(AvailableBalanceHint));
    }

    private void OnCurrencyChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(AmountLabel));
        OnPropertyChanged(nameof(AvailableBalanceHint));
    }

    [RelayCommand]
    private void Save()
    {
        ErrorMessage = string.Empty;

        if (!Date.HasValue)
        {
            ErrorMessage = _localization.GetString(LocalizationKeys.SavingsTransferDialogErrorInvalidDate);
            return;
        }

        if (!DecimalInputParser.TryParse(AmountText, out decimal amount) || amount <= 0m)
        {
            ErrorMessage = _localization.GetString(LocalizationKeys.SavingsTransferDialogErrorAmountPositive);
            return;
        }

        if (Type == SavingsTxType.Withdrawal && amount > SelectedTarget.AvailableBalance)
        {
            ErrorMessage = _localization.Format(
                LocalizationKeys.SavingsTransferDialogErrorInsufficientGoal,
                _currency.FormatAmount(amount, _localization.CurrentCulture),
                SelectedTarget.Label,
                _currency.FormatAmount(SelectedTarget.AvailableBalance, _localization.CurrentCulture));
            return;
        }

        Result = new SavingsTransaction
        {
            Date = DateOnly.FromDateTime(Date.Value),
            Type = Type,
            Amount = amount,
            GoalId = SelectedTarget.GoalId,
            Notes = Notes?.Trim() ?? string.Empty,
            CreatedAtUtc = DateTime.UtcNow
        };

        RequestClose?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel()
    {
        Result = null;
        RequestClose?.Invoke(false);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _localization.LanguageChanged -= OnLanguageChanged;
        _currency.CurrencyChanged -= OnCurrencyChanged;
    }
}

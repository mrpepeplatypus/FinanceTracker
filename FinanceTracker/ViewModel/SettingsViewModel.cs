using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceTracker.Core.Data;
using FinanceTracker.Currency;
using FinanceTracker.Localization;
using FinanceTracker.Services;

namespace FinanceTracker.ViewModel;

public partial class SettingsViewModel : ObservableObject
{
    public const int ClearDataConfirmDelaySeconds = 5;

    private readonly ILocalizationService _localization;
    private readonly ICurrencyService _currency;
    private readonly IAppDataResetService? _dataResetService;
    private readonly IDialogService? _dialogService;
    private Func<string>? _statusFormatter;

    public IReadOnlyList<LanguageOption> AvailableLanguages => _localization.SupportedLanguages;
    public IReadOnlyList<CurrencyOption> AvailableCurrencies => _currency.SupportedCurrencies;

    [ObservableProperty]
    private LanguageOption _selectedLanguage;

    [ObservableProperty]
    private CurrencyOption _selectedCurrency;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanClearAllData))]
    [NotifyCanExecuteChangedFor(nameof(ClearAllDataCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isStatusError;

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);
    public bool CanClearAllData => _dataResetService is not null && _dialogService is not null && !IsBusy;

    public SettingsViewModel(
        ILocalizationService? localization = null,
        ICurrencyService? currency = null,
        IAppDataResetService? dataResetService = null,
        IDialogService? dialogService = null)
    {
        _localization = localization ?? LocalizationService.Current;
        _currency = currency ?? CurrencyService.Current;
        _dataResetService = dataResetService;
        _dialogService = dialogService;

        _selectedLanguage = ResolveLanguageOption(_localization.CurrentLanguage);
        _selectedCurrency = ResolveCurrencyOption(_currency.CurrentCurrency);

        _localization.LanguageChanged += OnLanguageChanged;
        _currency.CurrencyChanged += OnCurrencyChanged;
    }

    partial void OnSelectedLanguageChanged(LanguageOption value)
    {
        if (value is null)
        {
            return;
        }

        _localization.SetLanguage(value.Language);
    }

    partial void OnSelectedCurrencyChanged(CurrencyOption value)
    {
        if (value is null)
        {
            return;
        }

        _currency.SetCurrency(value.Currency);
    }

    [RelayCommand(CanExecute = nameof(CanClearAllData))]
    private async Task ClearAllDataAsync()
    {
        if (_dataResetService is null || _dialogService is null || IsBusy)
        {
            return;
        }

        string title = _localization.GetString(LocalizationKeys.SettingsClearDataConfirmTitle);
        string message = _localization.GetString(LocalizationKeys.SettingsClearDataConfirmMessage);
        if (!_dialogService.ConfirmWithDelay(title, message, ClearDataConfirmDelaySeconds))
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _dataResetService.ClearAllDataAsync();
            IsStatusError = false;
            SetStatus(() => _localization.GetString(LocalizationKeys.SettingsClearDataSuccess));
        }
        catch (Exception ex)
        {
            string error = ex.Message;
            IsStatusError = true;
            SetStatus(() => _localization.Format(LocalizationKeys.SettingsClearDataError, error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        var matching = ResolveLanguageOption(_localization.CurrentLanguage);
        if (!Equals(SelectedLanguage, matching))
        {
            SelectedLanguage = matching;
        }

        if (_statusFormatter is not null)
        {
            StatusMessage = _statusFormatter();
        }
    }

    private void OnCurrencyChanged(object? sender, EventArgs e)
    {
        var matching = ResolveCurrencyOption(_currency.CurrentCurrency);
        if (!Equals(SelectedCurrency, matching))
        {
            SelectedCurrency = matching;
        }
    }

    private void SetStatus(Func<string> formatter)
    {
        _statusFormatter = formatter;
        StatusMessage = formatter();
    }

    private LanguageOption ResolveLanguageOption(AppLanguage language) =>
        AvailableLanguages.FirstOrDefault(o => o.Language == language) ?? AvailableLanguages[0];

    private CurrencyOption ResolveCurrencyOption(AppCurrency currency) =>
        AvailableCurrencies.FirstOrDefault(o => o.Currency == currency) ?? AvailableCurrencies[0];
}

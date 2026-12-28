using System.Windows;
using System.Windows.Interop;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
using FinanceTracker.Currency;
using FinanceTracker.Localization;
using FinanceTracker.View.Dialogs;
using FinanceTracker.View.InvestmentsView;
using FinanceTracker.View.Savings;
using FinanceTracker.ViewModel;

namespace FinanceTracker.Services;

public sealed class WpfDialogService : IDialogService
{
    private readonly IMarketDataService? _marketDataService;
    private readonly IFxRateService? _fxRateService;
    private readonly ILocalizationService _localization;
    private readonly ICurrencyService _currency;

    public WpfDialogService(
        IMarketDataService? marketDataService = null,
        IFxRateService? fxRateService = null,
        ILocalizationService? localization = null,
        ICurrencyService? currency = null)
    {
        _marketDataService = marketDataService;
        _fxRateService = fxRateService;
        _localization = localization ?? LocalizationService.Current;
        _currency = currency ?? CurrencyService.Current;
    }

    public Task<InvestmentTransaction?> ShowTransactionDialogAsync(
        InvestmentTransaction? existing = null,
        IReadOnlyCollection<string>? knownTickers = null,
        IReadOnlyDictionary<string, decimal>? fxRates = null,
        IReadOnlyDictionary<string, decimal>? heldQuantities = null,
        IReadOnlyCollection<InvestmentTransaction>? existingTransactions = null)
    {
        using var vm = new TransactionEditorViewModel(
            existing,
            knownTickers,
            fxRates,
            heldQuantities,
            _marketDataService,
            _fxRateService,
            _localization,
            existingTransactions);
        var dialog = new TransactionDialogWindow
        {
            DataContext = vm,
            Owner = ResolveOwner()
        };

        vm.RequestClose += confirmed => ApplyDialogResult(dialog, confirmed);

        bool? result = dialog.ShowDialog();
        return Task.FromResult(result == true ? vm.Result : null);
    }

    public Task<PriceOverrideDialogResult?> ShowPriceOverrideDialogAsync(
        string ticker,
        decimal currentPrice,
        string currency,
        bool hasExistingOverride)
    {
        var vm = new PriceOverrideViewModel(ticker, currentPrice, currency, hasExistingOverride, _localization);
        var dialog = new PriceOverrideDialogWindow
        {
            DataContext = vm,
            Owner = ResolveOwner()
        };

        vm.RequestClose += confirmed => ApplyDialogResult(dialog, confirmed);

        bool? result = dialog.ShowDialog();
        if (result != true)
        {
            return Task.FromResult<PriceOverrideDialogResult?>(null);
        }

        return Task.FromResult<PriceOverrideDialogResult?>(
            new PriceOverrideDialogResult(vm.Result, vm.ClearedOverride));
    }

    public Task<SavingsGoal?> ShowSavingsGoalDialogAsync(SavingsGoal? existing = null)
    {
        using var vm = new SavingsGoalEditorViewModel(existing, _localization, currency: _currency);
        var dialog = new SavingsGoalDialogWindow
        {
            DataContext = vm,
            Owner = ResolveOwner()
        };

        vm.RequestClose += confirmed => ApplyDialogResult(dialog, confirmed);

        bool? result = dialog.ShowDialog();
        return Task.FromResult(result == true ? vm.Result : null);
    }

    public Task<SavingsTransaction?> ShowSavingsTransferDialogAsync(
        SavingsTxType initialType,
        IReadOnlyList<SavingsTransferTargetOption> targetOptions,
        int? preselectedGoalId = null)
    {
        using var vm = new SavingsTransferViewModel(initialType, targetOptions, preselectedGoalId, _localization, currency: _currency);
        var dialog = new SavingsTransferDialogWindow
        {
            DataContext = vm,
            Owner = ResolveOwner()
        };

        vm.RequestClose += confirmed => ApplyDialogResult(dialog, confirmed);

        bool? result = dialog.ShowDialog();
        return Task.FromResult(result == true ? vm.Result : null);
    }

    public bool Confirm(string title, string message)
    {
        var vm = new ConfirmDialogViewModel(title, message);
        var dialog = new ConfirmDialogWindow(vm)
        {
            Owner = ResolveOwner()
        };

        return dialog.ShowDialog() == true;
    }

    public bool ConfirmWithDelay(string title, string message, int delaySeconds = 5)
    {
        var vm = new DelayedConfirmDialogViewModel(
            title,
            message,
            delaySeconds,
            _localization.GetString(LocalizationKeys.CommonYes),
            _localization.GetString(LocalizationKeys.CommonNo));

        var dialog = new DelayedConfirmDialogWindow(vm)
        {
            Owner = ResolveOwner()
        };

        return dialog.ShowDialog() == true;
    }

    private static void ApplyDialogResult(Window dialog, bool confirmed)
    {
        if (!ComponentDispatcher.IsThreadModal)
        {
            dialog.Close();
            return;
        }

        try
        {
            dialog.DialogResult = confirmed;
        }
        catch (InvalidOperationException)
        {
            dialog.Close();
        }
    }

    private static Window? ResolveOwner()
    {
        var main = Application.Current?.MainWindow;
        return main is { IsVisible: true } ? main : null;
    }
}

using System.Windows;
using FinanceTracker.Core.Domain;
using FinanceTracker.Core.Services;
using FinanceTracker.View.Dialogs;
using FinanceTracker.View.InvestmentsView;
using FinanceTracker.ViewModel;

namespace FinanceTracker.Services;

public sealed class WpfDialogService : IDialogService
{
    private readonly IMarketDataService? _marketDataService;
    private readonly IFxRateService? _fxRateService;

    public WpfDialogService(
        IMarketDataService? marketDataService = null,
        IFxRateService? fxRateService = null)
    {
        _marketDataService = marketDataService;
        _fxRateService = fxRateService;
    }

    public Task<InvestmentTransaction?> ShowTransactionDialogAsync(
        InvestmentTransaction? existing = null,
        IReadOnlyCollection<string>? knownTickers = null,
        IReadOnlyDictionary<string, decimal>? fxRates = null,
        IReadOnlyDictionary<string, decimal>? heldQuantities = null)
    {
        var vm = new TransactionEditorViewModel(
            existing,
            knownTickers,
            fxRates,
            heldQuantities,
            _marketDataService,
            _fxRateService);
        var dialog = new TransactionDialogWindow
        {
            DataContext = vm,
            Owner = ResolveOwner()
        };

        vm.RequestClose += confirmed => dialog.DialogResult = confirmed;

        bool? result = dialog.ShowDialog();
        return Task.FromResult(result == true ? vm.Result : null);
    }

    public Task<PriceOverrideDialogResult?> ShowPriceOverrideDialogAsync(
        string ticker,
        decimal currentPrice,
        string currency,
        bool hasExistingOverride)
    {
        var vm = new PriceOverrideViewModel(ticker, currentPrice, currency, hasExistingOverride);
        var dialog = new PriceOverrideDialogWindow
        {
            DataContext = vm,
            Owner = ResolveOwner()
        };

        vm.RequestClose += confirmed => dialog.DialogResult = confirmed;

        bool? result = dialog.ShowDialog();
        if (result != true)
        {
            return Task.FromResult<PriceOverrideDialogResult?>(null);
        }

        return Task.FromResult<PriceOverrideDialogResult?>(
            new PriceOverrideDialogResult(vm.Result, vm.ClearedOverride));
    }

    public Task<IReadOnlyList<FxRateEntry>?> ShowFxRatesDialogAsync(
        IReadOnlyDictionary<string, decimal> currentRates)
    {
        var vm = new FxRatesViewModel(currentRates);
        var dialog = new FxRatesDialogWindow
        {
            DataContext = vm,
            Owner = ResolveOwner()
        };

        vm.RequestClose += confirmed => dialog.DialogResult = confirmed;

        bool? result = dialog.ShowDialog();
        return Task.FromResult(result == true ? vm.Result : null);
    }

    public bool Confirm(string title, string message)
    {
        var dialog = new ConfirmDialogWindow(title, message)
        {
            Owner = ResolveOwner()
        };

        return dialog.ShowDialog() == true;
    }

    private static Window? ResolveOwner()
    {
        var main = Application.Current?.MainWindow;
        return main is { IsVisible: true } ? main : null;
    }
}

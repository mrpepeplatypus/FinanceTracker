using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Currency;
using FinanceTracker.Localization;
using FinanceTracker.Services;

namespace FinanceTracker.ViewModel;

public sealed class SpendingsListVM : CashFlowViewModel
{
    public SpendingsListVM(
        ICashFlowRepository repository,
        IDialogService dialogService,
        ILocalizationService? localization = null,
        ICurrencyService? currency = null,
        ISpendingCategoryCatalog? categoryCatalog = null)
        : base(
            repository,
            dialogService,
            CashFlowKind.Spending,
            headerTitleKey: LocalizationKeys.SpendingsHeader,
            totalLabelKey: LocalizationKeys.SpendingsTotalLabel,
            valueToolTipKey: LocalizationKeys.SpendingsValueToolTip,
            accentColorHex: "#EF5350",
            valueColorHex: "#EF5350",
            defaultCategoryNameKey: LocalizationKeys.SpendingsDefaultCategory,
            seedCategoryNameKeys: new[] { LocalizationKeys.SpendingsSeedRent, LocalizationKeys.SpendingsSeedGroceries },
            localization: localization,
            currency: currency,
            categoryCatalog: categoryCatalog ?? SpendingCategoryCatalog.Default)
    {
    }
}

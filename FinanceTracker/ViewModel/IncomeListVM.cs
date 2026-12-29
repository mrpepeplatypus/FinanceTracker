using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Currency;
using FinanceTracker.Localization;
using FinanceTracker.Services;

namespace FinanceTracker.ViewModel;

public sealed class IncomeListVM : CashFlowViewModel
{
    public IncomeListVM(
        ICashFlowRepository repository,
        IDialogService dialogService,
        ILocalizationService? localization = null,
        ICurrencyService? currency = null,
        IIncomeCategoryCatalog? categoryCatalog = null)
        : base(
            repository,
            dialogService,
            CashFlowKind.Income,
            headerTitleKey: LocalizationKeys.IncomesHeader,
            totalLabelKey: LocalizationKeys.IncomesTotalLabel,
            valueToolTipKey: LocalizationKeys.IncomesValueToolTip,
            accentColorHex: "#51CD59",
            valueColorHex: "#4CAF50",
            defaultCategoryNameKey: LocalizationKeys.IncomesDefaultCategory,
            seedCategoryNameKeys: new[] { LocalizationKeys.IncomesSeedJob, LocalizationKeys.IncomesSeedFreelancing },
            localization: localization,
            currency: currency,
            categoryCatalog: categoryCatalog ?? IncomeCategoryCatalog.Default)
    {
    }
}

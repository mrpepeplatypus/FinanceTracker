using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Services;

namespace FinanceTracker.ViewModel;

public sealed class SpendingsListVM : CashFlowViewModel
{
    public SpendingsListVM(ICashFlowRepository repository, IDialogService dialogService)
        : base(
            repository,
            dialogService,
            CashFlowKind.Spending,
            headerTitle: "YOUR SPENDINGS THIS MONTH",
            totalLabel: "TOTAL MONTHLY SPENDINGS",
            valueToolTip: "Total spending",
            accentColorHex: "#EF5350",
            valueColorHex: "#EF5350",
            defaultCategoryName: "New Spending",
            seedCategoryNames: new[] { "Rent", "Groceries" })
    {
    }
}

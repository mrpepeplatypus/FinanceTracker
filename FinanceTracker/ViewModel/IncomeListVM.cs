using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Services;

namespace FinanceTracker.ViewModel;

public sealed class IncomeListVM : CashFlowViewModel
{
    public IncomeListVM(ICashFlowRepository repository, IDialogService dialogService)
        : base(
            repository,
            dialogService,
            CashFlowKind.Income,
            headerTitle: "YOUR INCOMES THIS MONTH",
            totalLabel: "TOTAL MONTHLY INCOME",
            valueToolTip: "Total income",
            accentColorHex: "#51CD59",
            valueColorHex: "#4CAF50",
            defaultCategoryName: "New Income",
            seedCategoryNames: new[] { "Job", "Freelancing" })
    {
    }
}

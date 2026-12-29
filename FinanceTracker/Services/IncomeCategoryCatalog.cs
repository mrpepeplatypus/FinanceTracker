using FinanceTracker.Localization;

namespace FinanceTracker.Services;

public sealed class IncomeCategoryCatalog : LocalizedCategorySuggestionCatalog, IIncomeCategoryCatalog
{
    private static readonly CategoryDefinition[] Definitions =
    {
        new(LocalizationKeys.IncomeCategorySalary, "salary"),
        new(LocalizationKeys.IncomeCategoryPaycheck, "paycheck"),
        new(LocalizationKeys.IncomeCategoryBonus, "bonus"),
        new(LocalizationKeys.IncomeCategoryOvertime, "overtime"),
        new(LocalizationKeys.IncomeCategoryCommission, "commission"),
        new(LocalizationKeys.IncomeCategoryFreelance, "freelance"),
        new(LocalizationKeys.IncomeCategoryScholarship, "scholarship"),
        new(LocalizationKeys.IncomeCategoryRefund, "refund"),
        new(LocalizationKeys.IncomeCategoryCashback, "cashback"),
        new(LocalizationKeys.IncomeCategoryInterest, "interest"),
        new(LocalizationKeys.IncomeCategoryDividend, "dividend"),
        new(LocalizationKeys.IncomeCategorySale, "sale"),
        new(LocalizationKeys.IncomeCategoryGift, "gift"),
        new(LocalizationKeys.IncomeCategoryAllowance, "allowance"),
        new(LocalizationKeys.IncomeCategoryPrize, "prize"),
        new(LocalizationKeys.IncomeCategoryWinnings, "winnings"),
        new(LocalizationKeys.IncomeCategoryInternship, "internship"),
        new(LocalizationKeys.IncomeCategoryReimbursement, "reimbursement"),
        new(LocalizationKeys.IncomeCategoryRent, "rent"),
        new(LocalizationKeys.IncomeCategoryBenefit, "benefit"),
        new(LocalizationKeys.IncomeCategoryRelief, "relief"),
        new(LocalizationKeys.IncomeCategoryCompensation, "compensation"),
        new(LocalizationKeys.IncomeCategoryTip, "tip"),
        new(LocalizationKeys.IncomeCategoryInheritance, "inheritance"),
        new(LocalizationKeys.IncomeCategoryLoan, "loan"),
        new(LocalizationKeys.IncomeCategoryGrant, "grant"),
        new(LocalizationKeys.IncomeCategorySubsidy, "subsidy"),
        new(LocalizationKeys.IncomeCategoryInvestment, "investment"),
        new(LocalizationKeys.IncomeCategoryProfit, "profit"),
        new(LocalizationKeys.IncomeCategoryPayout, "payout"),
        new(LocalizationKeys.IncomeCategoryStipend, "stipend"),
        new(LocalizationKeys.IncomeCategoryRoyalty, "royalty"),
        new(LocalizationKeys.IncomeCategorySidehustle, "sidehustle"),
        new(LocalizationKeys.IncomeCategoryResale, "resale"),
        new(LocalizationKeys.IncomeCategoryCrypto, "crypto")
    };

    public static IncomeCategoryCatalog Default { get; } = new();

    public IncomeCategoryCatalog()
        : base(Definitions)
    {
    }
}


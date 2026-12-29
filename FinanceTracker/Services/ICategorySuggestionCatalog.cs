using FinanceTracker.Localization;
using FinanceTracker.Model;

namespace FinanceTracker.Services;

public interface ICategorySuggestionCatalog
{
    IReadOnlyList<CategorySuggestion> GetAll(ILocalizationService localization);
    IReadOnlyList<CategorySuggestion> Search(string? query, ILocalizationService localization);
    string? ResolveIconKey(string? categoryName);
}


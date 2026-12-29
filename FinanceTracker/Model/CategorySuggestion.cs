namespace FinanceTracker.Model;

public sealed record CategorySuggestion(string LocalizationKey, string Name, string IconKey);

public sealed record CategorySuggestionQuery(CashFlowEntryModel Entry, string Text);

public sealed record CategorySuggestionNavigation(CashFlowEntryModel Entry, string Text, int Delta);

public sealed record CategorySuggestionSelection(CashFlowEntryModel? Entry, CategorySuggestion Suggestion);


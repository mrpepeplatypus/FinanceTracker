using System.Globalization;
using System.Text;
using FinanceTracker.Localization;
using FinanceTracker.Model;

namespace FinanceTracker.Services;

public abstract class LocalizedCategorySuggestionCatalog : ICategorySuggestionCatalog
{
    protected readonly record struct CategoryDefinition(string LocalizationKey, string IconKey);

    private readonly CategoryDefinition[] _definitions;
    private readonly Dictionary<string, string> _normalizedNameToIconKey;

    protected LocalizedCategorySuggestionCatalog(CategoryDefinition[] definitions)
    {
        _definitions = definitions;
        _normalizedNameToIconKey = BuildIconLookup(definitions);
    }

    public IReadOnlyList<CategorySuggestion> GetAll(ILocalizationService localization)
    {
        var result = new List<CategorySuggestion>(_definitions.Length);
        foreach (var def in _definitions)
        {
            result.Add(new CategorySuggestion(def.LocalizationKey, localization.GetString(def.LocalizationKey), def.IconKey));
        }

        return result;
    }

    public IReadOnlyList<CategorySuggestion> Search(string? query, ILocalizationService localization)
    {
        string normalizedQuery = NormalizeForMatching(query);
        if (normalizedQuery.Length == 0)
        {
            return Array.Empty<CategorySuggestion>();
        }

        var alternateTable = localization.CurrentLanguage == AppLanguage.Polish
            ? LocalizationCatalog.English
            : LocalizationCatalog.Polish;

        var scored = new List<(int Rank, int Order, CategorySuggestion Suggestion)>();
        for (int i = 0; i < _definitions.Length; i++)
        {
            var def = _definitions[i];
            string displayName = localization.GetString(def.LocalizationKey);
            string normalizedName = NormalizeForMatching(displayName);

            int rank = GetMatchRank(normalizedName, normalizedQuery);
            if (rank < 0 && normalizedQuery.Length >= 2 &&
                alternateTable.TryGetValue(def.LocalizationKey, out string? alternateLabel))
            {
                int alternateRank = GetAlternateMatchRank(NormalizeForMatching(alternateLabel), normalizedQuery);
                if (alternateRank >= 0)
                {
                    rank = 4 + alternateRank;
                }
            }

            if (rank >= 0)
            {
                scored.Add((rank, i, new CategorySuggestion(def.LocalizationKey, displayName, def.IconKey)));
            }
        }

        scored.Sort(static (a, b) =>
        {
            int rankCompare = a.Rank.CompareTo(b.Rank);
            return rankCompare != 0 ? rankCompare : a.Order.CompareTo(b.Order);
        });

        var result = new List<CategorySuggestion>(scored.Count);
        foreach (var entry in scored)
        {
            result.Add(entry.Suggestion);
        }

        return result;
    }

    public string? ResolveIconKey(string? categoryName)
    {
        string normalized = NormalizeForMatching(categoryName);
        if (normalized.Length == 0)
        {
            return null;
        }

        return _normalizedNameToIconKey.TryGetValue(normalized, out string? iconKey) ? iconKey : null;
    }

    private static int GetMatchRank(string normalizedName, string normalizedQuery)
    {
        if (string.Equals(normalizedName, normalizedQuery, StringComparison.Ordinal))
        {
            return 0;
        }

        if (normalizedName.StartsWith(normalizedQuery, StringComparison.Ordinal))
        {
            return 1;
        }

        int wordPrefixIndex = normalizedName.IndexOf(' ' + normalizedQuery, StringComparison.Ordinal);
        if (wordPrefixIndex >= 0)
        {
            return 2;
        }

        return normalizedName.Contains(normalizedQuery, StringComparison.Ordinal) ? 3 : -1;
    }

    private static int GetAlternateMatchRank(string normalizedAlternateName, string normalizedQuery)
    {
        if (string.Equals(normalizedAlternateName, normalizedQuery, StringComparison.Ordinal))
        {
            return 0;
        }

        if (normalizedAlternateName.StartsWith(normalizedQuery, StringComparison.Ordinal))
        {
            return 1;
        }

        int wordPrefixIndex = normalizedAlternateName.IndexOf(' ' + normalizedQuery, StringComparison.Ordinal);
        return wordPrefixIndex >= 0 ? 2 : -1;
    }

    private static Dictionary<string, string> BuildIconLookup(CategoryDefinition[] definitions)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var def in definitions)
        {
            Register(map, LocalizationCatalog.English, def.LocalizationKey, def.IconKey);
            Register(map, LocalizationCatalog.Polish, def.LocalizationKey, def.IconKey);
        }

        return map;
    }

    private static void Register(
        Dictionary<string, string> map,
        IReadOnlyDictionary<string, string> catalog,
        string key,
        string iconKey)
    {
        if (catalog.TryGetValue(key, out string? label))
        {
            string normalized = NormalizeForMatching(label);
            if (normalized.Length > 0)
            {
                map.TryAdd(normalized, iconKey);
            }
        }
    }

    internal static string NormalizeForMatching(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string decomposed = value.Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (char ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            // Polish ł/Ł does not decompose under FormD, so fold it explicitly for diacritic-free typing.
            char folded = ch switch
            {
                'ł' or 'Ł' => 'l',
                _ => char.ToLowerInvariant(ch)
            };
            builder.Append(folded);
        }

        return builder.ToString();
    }
}


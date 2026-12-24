using System.ComponentModel;
using System.Globalization;
using System.Windows.Markup;
using FinanceTracker.Core.Domain;

namespace FinanceTracker.Localization;

public interface ILocalizationService : INotifyPropertyChanged
{
    AppLanguage CurrentLanguage { get; }
    CultureInfo CurrentCulture { get; }
    XmlLanguage CurrentXmlLanguage { get; }
    IReadOnlyList<LanguageOption> SupportedLanguages { get; }

    string this[string key] { get; }
    string GetString(string key);
    string Format(string key, params object[] args);
    string GetMonthName(int month);
    string GetAbbreviatedMonthName(int month);
    string FormatAssetClass(AssetClass assetClass, bool plural = false);
    string FormatTransactionType(InvestmentTxType type);
    string FormatPriceSource(string priceSource);
    string FormatSavingsPeriod(SavingsPeriodType periodType);
    string FormatSavingsTransactionType(SavingsTxType type);

    event EventHandler? LanguageChanged;
    void SetLanguage(AppLanguage language);
}


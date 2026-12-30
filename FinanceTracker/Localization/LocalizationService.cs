using System.ComponentModel;
using System.Globalization;
using System.Windows.Markup;
using FinanceTracker.Core.Domain;
using FinanceTracker.Services;

namespace FinanceTracker.Localization;

public sealed class LocalizationService : ILocalizationService
{
    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-GB");
    private static readonly CultureInfo PolishCulture = CultureInfo.GetCultureInfo("pl-PL");
    private static readonly XmlLanguage EnglishXmlLanguage = XmlLanguage.GetLanguage("en-GB");
    private static readonly XmlLanguage PolishXmlLanguage = XmlLanguage.GetLanguage("pl-PL");

    private static LocalizationService _current = new();

    private readonly IUserSettingsStore? _settingsStore;
    private AppLanguage _currentLanguage;

    public static LocalizationService Current => _current;

    public IReadOnlyList<LanguageOption> SupportedLanguages { get; } = new[]
    {
        new LanguageOption(AppLanguage.English, "en", "English"),
        new LanguageOption(AppLanguage.Polish, "pl", "Polski")
    };

    public AppLanguage CurrentLanguage => _currentLanguage;

    public CultureInfo CurrentCulture => _currentLanguage switch
    {
        AppLanguage.Polish => PolishCulture,
        _ => EnglishCulture
    };

    public XmlLanguage CurrentXmlLanguage => _currentLanguage switch
    {
        AppLanguage.Polish => PolishXmlLanguage,
        _ => EnglishXmlLanguage
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? LanguageChanged;

    public LocalizationService(IUserSettingsStore? settingsStore = null)
    {
        _settingsStore = settingsStore;
        _currentLanguage = settingsStore?.LoadLanguage() ?? AppLanguage.English;
        ApplyThreadCulture(CurrentCulture);
    }

    public static void SetCurrent(LocalizationService instance)
    {
        _current = instance ?? throw new ArgumentNullException(nameof(instance));
    }

    public string this[string key] => GetString(key);

    public string GetString(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return string.Empty;
        }

        var table = LocalizationCatalog.GetTable(_currentLanguage);
        if (table.TryGetValue(key, out string? value))
        {
            return value;
        }

        return LocalizationCatalog.English.TryGetValue(key, out string? fallback) ? fallback : key;
    }

    public string Format(string key, params object[] args) =>
        string.Format(CurrentCulture, GetString(key), args);

    public string GetMonthName(int month)
    {
        if (month is < 1 or > 12)
        {
            return string.Empty;
        }

        return CurrentCulture.DateTimeFormat.MonthNames[month - 1];
    }

    public string GetAbbreviatedMonthName(int month)
    {
        if (month is < 1 or > 12)
        {
            return string.Empty;
        }

        string raw = CurrentCulture.DateTimeFormat.AbbreviatedMonthNames[month - 1].TrimEnd('.');
        if (raw.Length == 0)
        {
            return string.Empty;
        }

        return char.ToUpper(raw[0], CurrentCulture) + raw[1..];
    }

    public string FormatAssetClass(AssetClass assetClass, bool plural = false) => (assetClass, plural) switch
    {
        (AssetClass.Etf, true) => GetString(LocalizationKeys.AssetClassPluralEtf),
        (AssetClass.Stock, true) => GetString(LocalizationKeys.AssetClassPluralStock),
        (AssetClass.Bond, true) => GetString(LocalizationKeys.AssetClassPluralBond),
        (AssetClass.Crypto, true) => GetString(LocalizationKeys.AssetClassPluralCrypto),
        (AssetClass.Cash, true) => GetString(LocalizationKeys.AssetClassPluralCash),
        (AssetClass.Etf, false) => GetString(LocalizationKeys.AssetClassEtf),
        (AssetClass.Stock, false) => GetString(LocalizationKeys.AssetClassStock),
        (AssetClass.Bond, false) => GetString(LocalizationKeys.AssetClassBond),
        (AssetClass.Crypto, false) => GetString(LocalizationKeys.AssetClassCrypto),
        (AssetClass.Cash, false) => GetString(LocalizationKeys.AssetClassCash),
        _ => assetClass.ToString()
    };

    public string FormatTransactionType(InvestmentTxType type) => type switch
    {
        InvestmentTxType.Buy => GetString(LocalizationKeys.TxTypeBuy),
        InvestmentTxType.Sell => GetString(LocalizationKeys.TxTypeSell),
        InvestmentTxType.Dividend => GetString(LocalizationKeys.TxTypeDividend),
        InvestmentTxType.Interest => GetString(LocalizationKeys.TxTypeInterest),
        InvestmentTxType.Deposit => GetString(LocalizationKeys.TxTypeDeposit),
        InvestmentTxType.Withdrawal => GetString(LocalizationKeys.TxTypeWithdrawal),
        _ => type.ToString()
    };

    public string FormatPriceSource(string priceSource) => priceSource switch
    {
        "Live" => GetString(LocalizationKeys.PriceSourceLive),
        "Manual" => GetString(LocalizationKeys.PriceSourceManual),
        "Bond Accrual" => GetString(LocalizationKeys.PriceSourceBondAccrual),
        "Last Trade" => GetString(LocalizationKeys.PriceSourceLastTrade),
        _ => priceSource
    };

    public string FormatSavingsPeriod(SavingsPeriodType periodType) => periodType switch
    {
        SavingsPeriodType.Monthly => GetString(LocalizationKeys.SavingsPeriodMonthly),
        SavingsPeriodType.Quarterly => GetString(LocalizationKeys.SavingsPeriodQuarterly),
        SavingsPeriodType.Yearly => GetString(LocalizationKeys.SavingsPeriodYearly),
        SavingsPeriodType.Custom => GetString(LocalizationKeys.SavingsPeriodCustom),
        SavingsPeriodType.Indefinite => GetString(LocalizationKeys.SavingsPeriodIndefinite),
        _ => periodType.ToString()
    };

    public string FormatSavingsTransactionType(SavingsTxType type) => type switch
    {
        SavingsTxType.Deposit => GetString(LocalizationKeys.SavingsTxDeposit),
        SavingsTxType.Withdrawal => GetString(LocalizationKeys.SavingsTxWithdrawal),
        _ => type.ToString()
    };

    public void SetLanguage(AppLanguage language)
    {
        if (_currentLanguage == language)
        {
            return;
        }

        _currentLanguage = language;
        ApplyThreadCulture(CurrentCulture);
        _settingsStore?.SaveLanguage(language);

        OnPropertyChanged(nameof(CurrentLanguage));
        OnPropertyChanged(nameof(CurrentCulture));
        OnPropertyChanged(nameof(CurrentXmlLanguage));
        OnPropertyChanged("Item[]");
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    private static void ApplyThreadCulture(CultureInfo culture)
    {
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
    }

    private void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}


using System.IO;
using System.Text.Json;
using FinanceTracker.Currency;
using FinanceTracker.Localization;

namespace FinanceTracker.Services;

public sealed class JsonUserSettingsStore : IUserSettingsStore
{
    private sealed class SettingsDto
    {
        public string? Language { get; set; }
        public string? Currency { get; set; }
    }

    private readonly string _filePath;

    public JsonUserSettingsStore(string filePath)
    {
        _filePath = filePath;
    }

    public AppLanguage LoadLanguage() => ParseLanguage(ReadDto().Language);

    public void SaveLanguage(AppLanguage language)
    {
        var dto = ReadDto();
        dto.Language = ToLanguageCode(language);
        WriteDto(dto);
    }

    public AppCurrency LoadCurrency() => ParseCurrency(ReadDto().Currency);

    public void SaveCurrency(AppCurrency currency)
    {
        var dto = ReadDto();
        dto.Currency = ToCurrencyCode(currency);
        WriteDto(dto);
    }

    private SettingsDto ReadDto()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new SettingsDto();
            }

            string json = File.ReadAllText(_filePath);
            return JsonSerializer.Deserialize<SettingsDto>(json) ?? new SettingsDto();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new SettingsDto();
        }
    }

    private void WriteDto(SettingsDto dto)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_filePath, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep in-memory settings active even if settings persistence is blocked.
        }
    }

    private static AppLanguage ParseLanguage(string? code) =>
        string.Equals(code?.Trim(), "pl", StringComparison.OrdinalIgnoreCase)
            ? AppLanguage.Polish
            : AppLanguage.English;

    private static string ToLanguageCode(AppLanguage language) => language switch
    {
        AppLanguage.Polish => "pl",
        _ => "en"
    };

    private static AppCurrency ParseCurrency(string? code) =>
        code?.Trim().ToUpperInvariant() switch
        {
            "EUR" => AppCurrency.Eur,
            "USD" => AppCurrency.Usd,
            "GBP" => AppCurrency.Gbp,
            "CHF" => AppCurrency.Chf,
            _ => AppCurrency.Pln
        };

    private static string ToCurrencyCode(AppCurrency currency) => currency switch
    {
        AppCurrency.Eur => "EUR",
        AppCurrency.Usd => "USD",
        AppCurrency.Gbp => "GBP",
        AppCurrency.Chf => "CHF",
        _ => "PLN"
    };
}


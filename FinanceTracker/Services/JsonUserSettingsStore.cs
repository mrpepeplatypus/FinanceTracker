using System.IO;
using System.Text.Json;
using FinanceTracker.Localization;

namespace FinanceTracker.Services;

public sealed class JsonUserSettingsStore : IUserSettingsStore
{
    private sealed class SettingsDto
    {
        public string? Language { get; set; }
    }

    private readonly string _filePath;

    public JsonUserSettingsStore(string filePath)
    {
        _filePath = filePath;
    }

    public AppLanguage LoadLanguage()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return AppLanguage.English;
            }

            string json = File.ReadAllText(_filePath);
            var dto = JsonSerializer.Deserialize<SettingsDto>(json);
            return ParseLanguage(dto?.Language);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return AppLanguage.English;
        }
    }

    public void SaveLanguage(AppLanguage language)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var dto = new SettingsDto { Language = ToCode(language) };
            string json = JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_filePath, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep the in-memory language active even if settings persistence is blocked.
        }
    }

    private static AppLanguage ParseLanguage(string? code) =>
        string.Equals(code?.Trim(), "pl", StringComparison.OrdinalIgnoreCase)
            ? AppLanguage.Polish
            : AppLanguage.English;

    private static string ToCode(AppLanguage language) => language switch
    {
        AppLanguage.Polish => "pl",
        _ => "en"
    };
}


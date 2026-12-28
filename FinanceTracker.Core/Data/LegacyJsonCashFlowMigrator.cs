using System.Globalization;
using System.Text.Json;
using FinanceTracker.Core.Domain;

namespace FinanceTracker.Core.Data;

public sealed record JsonMigrationResult(bool Migrated, bool BackedUpCorruptFile, string? BackupPath);

public static class LegacyJsonCashFlowMigrator
{
    private sealed class LegacyItemDto
    {
        public string Name { get; set; } = string.Empty;
        public decimal Value { get; set; }
        public DateTime? LastEdited { get; set; }
        public string? ColorHex { get; set; }
    }

    private sealed class LegacyDataDto
    {
        public List<LegacyItemDto>? Incomes { get; set; }
        public Dictionary<string, List<LegacyItemDto>>? IncomesByMonth { get; set; }
        public List<LegacyItemDto>? Spendings { get; set; }
        public Dictionary<string, List<LegacyItemDto>>? SpendingsByMonth { get; set; }
    }

    public static async Task<JsonMigrationResult> MigrateIfNeededAsync(
        ICashFlowRepository repository,
        string legacyJsonPath,
        DateOnly? fallbackMonth = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(legacyJsonPath))
        {
            return new JsonMigrationResult(false, false, null);
        }

        if (await repository.HasAnyItemsAsync(cancellationToken))
        {
            ArchiveMigratedFile(legacyJsonPath);
            return new JsonMigrationResult(false, false, null);
        }

        LegacyDataDto? loaded;
        try
        {
            string json = await File.ReadAllTextAsync(legacyJsonPath, cancellationToken);
            loaded = JsonSerializer.Deserialize<LegacyDataDto>(json);
            if (loaded is null)
            {
                string backup = BackupUnreadableFile(legacyJsonPath);
                return new JsonMigrationResult(false, true, backup);
            }
        }
        catch (Exception)
        {
            string backup = BackupUnreadableFile(legacyJsonPath);
            return new JsonMigrationResult(false, true, backup);
        }

        DateOnly today = fallbackMonth ?? DateOnly.FromDateTime(DateTime.Today);
        string fallbackKey = $"{today.Year:D4}-{today.Month:D2}";

        var incomesByMonth = loaded.IncomesByMonth ?? new Dictionary<string, List<LegacyItemDto>>();
        if (incomesByMonth.Count == 0 && loaded.Incomes is { Count: > 0 })
        {
            incomesByMonth[fallbackKey] = loaded.Incomes;
        }

        var spendingsByMonth = loaded.SpendingsByMonth ?? new Dictionary<string, List<LegacyItemDto>>();
        if (spendingsByMonth.Count == 0 && loaded.Spendings is { Count: > 0 })
        {
            spendingsByMonth[fallbackKey] = loaded.Spendings;
        }

        await ImportBucketAsync(repository, CashFlowKind.Income, incomesByMonth, cancellationToken);
        await ImportBucketAsync(repository, CashFlowKind.Spending, spendingsByMonth, cancellationToken);
        ArchiveMigratedFile(legacyJsonPath);

        return new JsonMigrationResult(true, false, null);
    }

    private static async Task ImportBucketAsync(
        ICashFlowRepository repository,
        CashFlowKind kind,
        Dictionary<string, List<LegacyItemDto>> byMonth,
        CancellationToken cancellationToken)
    {
        foreach (var (monthKey, dtos) in byMonth)
        {
            if (!TryParseMonthKey(monthKey, out int year, out int month) || dtos is null || dtos.Count == 0)
            {
                continue;
            }

            var items = dtos.Select((dto, idx) => new CashFlowItem
            {
                Year = year,
                Month = month,
                Kind = kind,
                Name = dto.Name ?? string.Empty,
                Value = dto.Value,
                LastEditedUtc = dto.LastEdited?.ToUniversalTime(),
                ColorHex = dto.ColorHex,
                SortOrder = idx
            }).ToList();

            await repository.SaveMonthAsync(kind, year, month, items, cancellationToken);
        }
    }

    private static bool TryParseMonthKey(string key, out int year, out int month)
    {
        year = 0;
        month = 0;
        if (string.IsNullOrWhiteSpace(key) || key.Length != 7 || key[4] != '-')
        {
            return false;
        }

        return int.TryParse(key.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out year)
            && int.TryParse(key.AsSpan(5, 2), NumberStyles.None, CultureInfo.InvariantCulture, out month)
            && month is >= 1 and <= 12;
    }

    private static void ArchiveMigratedFile(string filePath)
    {
        try
        {
            if (File.Exists(filePath))
            {
                File.Move(filePath, $"{filePath}.migrated.bak", overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string BackupUnreadableFile(string filePath)
    {
        string timestamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        string backupPath = $"{filePath}.corrupt.{timestamp}.bak";
        File.Move(filePath, backupPath, overwrite: true);
        return backupPath;
    }
}


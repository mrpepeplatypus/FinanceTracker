using System.IO;
using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinanceTracker.Tests;

public sealed class CashFlowRepositoryAndMigrationTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private SqliteCashFlowRepository _repository = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(_connection)
            .Options;

        _repository = new SqliteCashFlowRepository(() => new InvestmentsDbContext(options));
        await _repository.InitializeAsync();
    }

    public async Task DisposeAsync()
    {
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task SaveAndLoadMonth_IsolatesKindAndMonthAndPreservesOrder()
    {
        await _repository.SaveMonthAsync(CashFlowKind.Income, 2026, 11, new[]
        {
            new CashFlowItem { Name = "Job", Value = 8000m, ColorHex = "#2ECC71" },
            new CashFlowItem { Name = "Bonus", Value = 1500m, ColorHex = "#3498DB" }
        });

        await _repository.SaveMonthAsync(CashFlowKind.Spending, 2026, 11, new[]
        {
            new CashFlowItem { Name = "Rent", Value = 3200m, ColorHex = "#E74C3C" }
        });

        var incomes = await _repository.GetByMonthAsync(CashFlowKind.Income, 2026, 11);
        var spendings = await _repository.GetByMonthAsync(CashFlowKind.Spending, 2026, 11);
        var nextMonth = await _repository.GetByMonthAsync(CashFlowKind.Income, 2026, 12);

        Assert.Equal(2, incomes.Count);
        Assert.Equal("Job", incomes[0].Name);
        Assert.Equal("Bonus", incomes[1].Name);
        Assert.Single(spendings);
        Assert.Equal(3200m, spendings[0].Value);
        Assert.Empty(nextMonth);
    }

    [Fact]
    public async Task LegacyJsonMigrator_ImportsValidMonthlyDataIntoSqlite()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ft_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string jsonPath = Path.Combine(tempDir, "data.json");

        try
        {
            await File.WriteAllTextAsync(jsonPath, """
                {
                  "IncomesByMonth": {
                    "2026-10": [
                      { "Name": "Job", "Value": 9500.50, "ColorHex": "#2ECC71" }
                    ]
                  },
                  "SpendingsByMonth": {
                    "2026-10": [
                      { "Name": "Groceries", "Value": 1200.25, "ColorHex": "#E74C3C" }
                    ]
                  }
                }
                """);

            var result = await LegacyJsonCashFlowMigrator.MigrateIfNeededAsync(_repository, jsonPath);

            Assert.True(result.Migrated);
            Assert.False(result.BackedUpCorruptFile);

            var incomes = await _repository.GetByMonthAsync(CashFlowKind.Income, 2026, 10);
            var spendings = await _repository.GetByMonthAsync(CashFlowKind.Spending, 2026, 10);
            Assert.Equal(9500.50m, Assert.Single(incomes).Value);
            Assert.Equal(1200.25m, Assert.Single(spendings).Value);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task LegacyJsonMigrator_CorruptJson_CreatesBackupInsteadOfWiping()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ft_corrupt_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string jsonPath = Path.Combine(tempDir, "data.json");

        try
        {
            await File.WriteAllTextAsync(jsonPath, "{ invalid json");

            var result = await LegacyJsonCashFlowMigrator.MigrateIfNeededAsync(_repository, jsonPath);

            Assert.False(result.Migrated);
            Assert.True(result.BackedUpCorruptFile);
            Assert.NotNull(result.BackupPath);
            Assert.True(File.Exists(result.BackupPath));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task LegacyJsonMigrator_ArchivesMigratedFile_SoSubsequentEmptyDatabaseDoesNotResurrectData()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ft_archive_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string jsonPath = Path.Combine(tempDir, "data.json");

        try
        {
            await File.WriteAllTextAsync(jsonPath, """
                {
                  "IncomesByMonth": {
                    "2026-10": [
                      { "Name": "Job", "Value": 5000.00, "ColorHex": "#2ECC71" }
                    ]
                  }
                }
                """);

            var firstRun = await LegacyJsonCashFlowMigrator.MigrateIfNeededAsync(_repository, jsonPath);
            Assert.True(firstRun.Migrated);
            Assert.False(File.Exists(jsonPath));
            Assert.True(File.Exists($"{jsonPath}.migrated.bak"));

            await _repository.SaveMonthAsync(CashFlowKind.Income, 2026, 10, Array.Empty<CashFlowItem>());
            Assert.False(await _repository.HasAnyItemsAsync());

            var secondRun = await LegacyJsonCashFlowMigrator.MigrateIfNeededAsync(_repository, jsonPath);
            Assert.False(secondRun.Migrated);
            Assert.False(await _repository.HasAnyItemsAsync());
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}

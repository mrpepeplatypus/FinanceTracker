using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinanceTracker.Tests;

public sealed class SqliteInvestmentRepositoryTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private SqliteInvestmentRepository _repository = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        var options = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(_connection)
            .Options;

        _repository = new SqliteInvestmentRepository(() => new InvestmentsDbContext(options));
        await _repository.InitializeAsync();
    }

    public async Task DisposeAsync()
    {
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task AddUpdateDeleteTransaction_PreservesFullDecimalPrecisionAndDateOnly()
    {
        var created = await _repository.AddTransactionAsync(new InvestmentTransaction
        {
            Date = new DateOnly(2026, 4, 15),
            Type = InvestmentTxType.Buy,
            Ticker = "btc",
            AssetClass = AssetClass.Crypto,
            Quantity = 0.00123456m,
            UnitPrice = 312456.7891m,
            Currency = "pln",
            ExchangeRateToPln = 1m,
            Fee = 1.2345m
        });

        Assert.True(created.Id > 0);

        var loaded = await _repository.GetAllTransactionsAsync();
        var item = Assert.Single(loaded);
        Assert.Equal("BTC", item.Ticker);
        Assert.Equal("PLN", item.Currency);
        Assert.Equal(new DateOnly(2026, 4, 15), item.Date);
        Assert.Equal(0.00123456m, item.Quantity);
        Assert.Equal(312456.7891m, item.UnitPrice);
        Assert.Equal(1.2345m, item.Fee);

        item.Quantity = 0.00250000m;
        await _repository.UpdateTransactionAsync(item);

        var afterUpdate = Assert.Single(await _repository.GetAllTransactionsAsync());
        Assert.Equal(0.00250000m, afterUpdate.Quantity);

        await _repository.DeleteTransactionAsync(item.Id);
        Assert.Empty(await _repository.GetAllTransactionsAsync());
    }

    [Fact]
    public async Task UpsertMarketPrice_InsertsAndUpdatesCachedOverride()
    {
        await _repository.UpsertMarketPriceAsync(new MarketPriceEntry
        {
            Ticker = "spyl.de",
            Price = 52.345m,
            Currency = "PLN",
            IsManualOverride = true
        });

        await _repository.UpsertMarketPriceAsync(new MarketPriceEntry
        {
            Ticker = "SPYL.DE",
            Price = 55.125m,
            Currency = "PLN",
            IsManualOverride = true
        });

        var prices = await _repository.GetAllMarketPricesAsync();
        Assert.True(prices.TryGetValue("SPYL.DE", out var entry));
        Assert.Equal(55.125m, entry.Price);
        Assert.True(entry.IsManualOverride);

        await _repository.DeleteMarketPriceAsync("spyl.de");
        var afterDelete = await _repository.GetAllMarketPricesAsync();
        Assert.False(afterDelete.ContainsKey("SPYL.DE"));
    }

    [Fact]
    public async Task UpsertFxRate_InsertsUpdatesAndNormalizesCurrency()
    {
        await _repository.UpsertFxRateAsync(new FxRateEntry
        {
            Currency = "eur",
            RateToPln = 4.25m
        });

        await _repository.UpsertFxRateAsync(new FxRateEntry
        {
            Currency = "EUR",
            RateToPln = 4.31m
        });

        var rates = await _repository.GetAllFxRatesAsync();
        Assert.Equal(1m, rates["PLN"]);
        Assert.Equal(4.31m, rates["EUR"]);
    }

    [Fact]
    public async Task UpdateAndDelete_MissingId_NoOpsCleanly()
    {
        await _repository.UpdateTransactionAsync(new InvestmentTransaction
        {
            Id = 9999,
            Date = new DateOnly(2026, 1, 1),
            Type = InvestmentTxType.Deposit,
            UnitPrice = 100m
        });

        await _repository.DeleteTransactionAsync(9999);
        Assert.Empty(await _repository.GetAllTransactionsAsync());
    }

    [Fact]
    public async Task InitializeAsync_LegacyEnsureCreatedDatabase_MigratesCleanly()
    {
        await using var legacyConn = new SqliteConnection("Data Source=:memory:");
        await legacyConn.OpenAsync();

        // Simulate a pre-migration database that already has the initial investment tables.
        await using (var cmd = legacyConn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE investment_transactions (
                    id INTEGER NOT NULL CONSTRAINT PK_investment_transactions PRIMARY KEY AUTOINCREMENT,
                    tx_date TEXT NOT NULL,
                    tx_type INTEGER NOT NULL,
                    ticker TEXT NOT NULL,
                    asset_class INTEGER NOT NULL,
                    quantity TEXT NOT NULL,
                    unit_price TEXT NOT NULL,
                    currency TEXT NOT NULL,
                    exchange_rate_to_pln TEXT NOT NULL,
                    fee TEXT NOT NULL,
                    tax TEXT NOT NULL,
                    notes TEXT NOT NULL
                );
                CREATE TABLE market_prices (
                    ticker TEXT NOT NULL CONSTRAINT PK_market_prices PRIMARY KEY,
                    price TEXT NOT NULL,
                    currency TEXT NOT NULL,
                    updated_at_utc TEXT NOT NULL,
                    is_manual_override INTEGER NOT NULL
                );
                CREATE TABLE fx_rates (
                    currency TEXT NOT NULL CONSTRAINT PK_fx_rates PRIMARY KEY,
                    rate_to_pln TEXT NOT NULL,
                    updated_at_utc TEXT NOT NULL
                );
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        var opts = new DbContextOptionsBuilder<InvestmentsDbContext>()
            .UseSqlite(legacyConn)
            .Options;

        var cashFlowRepo = new SqliteCashFlowRepository(() => new InvestmentsDbContext(opts));
        await cashFlowRepo.InitializeAsync();

        await cashFlowRepo.SaveMonthAsync(
            CashFlowKind.Income,
            2026,
            12,
            new[] { new CashFlowItem { Name = "Salary", Value = 10000m, ColorHex = "#2ECC71" } });

        var loaded = await cashFlowRepo.GetByMonthAsync(CashFlowKind.Income, 2026, 12);
        var item = Assert.Single(loaded);
        Assert.Equal("Salary", item.Name);
        Assert.Equal(10000m, item.Value);
    }
}


using System.Globalization;
using FinanceTracker.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace FinanceTracker.Core.Data;

public sealed class InvestmentsDbContext : DbContext
{
    public DbSet<InvestmentTransaction> Transactions => Set<InvestmentTransaction>();
    public DbSet<MarketPriceEntry> MarketPrices => Set<MarketPriceEntry>();
    public DbSet<MarketPriceHistoryEntry> MarketPriceHistory => Set<MarketPriceHistoryEntry>();
    public DbSet<PolishBondTermsEntry> PolishBondTerms => Set<PolishBondTermsEntry>();
    public DbSet<FxRateEntry> FxRates => Set<FxRateEntry>();
    public DbSet<CashFlowItem> CashFlowItems => Set<CashFlowItem>();
    public DbSet<SavingsGoal> SavingsGoals => Set<SavingsGoal>();
    public DbSet<SavingsTransaction> SavingsTransactions => Set<SavingsTransaction>();

    internal DbContextOptions Options { get; }

    public InvestmentsDbContext(DbContextOptions<InvestmentsDbContext> options)
        : base(options)
    {
        Options = options;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // SQLite lacks a native decimal type; invariant TEXT preserves 128-bit precision.
        var decimalToText = new ValueConverter<decimal, string>(
            v => v.ToString(CultureInfo.InvariantCulture),
            s => decimal.Parse(s, CultureInfo.InvariantCulture));

        var dateOnlyToIso = new ValueConverter<DateOnly, string>(
            d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            s => DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None));

        modelBuilder.Entity<InvestmentTransaction>(entity =>
        {
            entity.ToTable("investment_transactions");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(e => e.Date).HasColumnName("tx_date").HasConversion(dateOnlyToIso).IsRequired();
            entity.Property(e => e.Type).HasColumnName("tx_type").HasConversion<int>().IsRequired();
            entity.Property(e => e.Ticker).HasColumnName("ticker").HasMaxLength(32).IsRequired();
            entity.Property(e => e.AssetClass).HasColumnName("asset_class").HasConversion<int>().IsRequired();
            entity.Property(e => e.Quantity).HasColumnName("quantity").HasConversion(decimalToText).IsRequired();
            entity.Property(e => e.UnitPrice).HasColumnName("unit_price").HasConversion(decimalToText).IsRequired();
            entity.Property(e => e.Currency).HasColumnName("currency").HasMaxLength(8).IsRequired();
            entity.Property(e => e.ExchangeRateToPln).HasColumnName("exchange_rate_to_pln").HasConversion(decimalToText).IsRequired();
            entity.Property(e => e.Fee).HasColumnName("fee").HasConversion(decimalToText).IsRequired();
            entity.Property(e => e.Tax).HasColumnName("tax").HasConversion(decimalToText).IsRequired();
            entity.Property(e => e.Notes).HasColumnName("notes").HasMaxLength(256).IsRequired();

            entity.Ignore(e => e.GrossAmountInCurrency);
            entity.Ignore(e => e.TotalPln);

            entity.HasIndex(e => new { e.Date, e.Id }).HasDatabaseName("IX_investment_transactions_date");
            entity.HasIndex(e => e.Ticker).HasDatabaseName("IX_investment_transactions_ticker");
        });

        modelBuilder.Entity<MarketPriceEntry>(entity =>
        {
            entity.ToTable("market_prices");
            entity.HasKey(e => e.Ticker);

            entity.Property(e => e.Ticker).HasColumnName("ticker").HasMaxLength(32).IsRequired();
            entity.Property(e => e.Price).HasColumnName("price").HasConversion(decimalToText).IsRequired();
            entity.Property(e => e.Currency).HasColumnName("currency").HasMaxLength(8).IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();
            entity.Property(e => e.IsManualOverride).HasColumnName("is_manual_override").IsRequired();
        });

        modelBuilder.Entity<MarketPriceHistoryEntry>(entity =>
        {
            entity.ToTable("market_price_history");
            entity.HasKey(e => new { e.Ticker, e.PriceDate });

            entity.Property(e => e.Ticker).HasColumnName("ticker").HasMaxLength(32).IsRequired();
            entity.Property(e => e.PriceDate).HasColumnName("price_date").HasConversion(dateOnlyToIso).IsRequired();
            entity.Property(e => e.ClosePrice).HasColumnName("close_price").HasConversion(decimalToText).IsRequired();
            entity.Property(e => e.Currency).HasColumnName("currency").HasMaxLength(8).IsRequired();

            entity.HasIndex(e => e.PriceDate).HasDatabaseName("IX_market_price_history_price_date");
        });

        modelBuilder.Entity<PolishBondTermsEntry>(entity =>
        {
            entity.ToTable("polish_bond_terms");
            entity.HasKey(e => e.Ticker);

            entity.Property(e => e.Ticker).HasColumnName("ticker").HasMaxLength(32).IsRequired();
            entity.Property(e => e.FirstYearRatePercent).HasColumnName("first_year_rate_percent").HasConversion(decimalToText).IsRequired();
            entity.Property(e => e.MarginPercent).HasColumnName("margin_percent").HasConversion(decimalToText).IsRequired();
            entity.Property(e => e.ReferenceOrCpiPercent).HasColumnName("reference_or_cpi_percent").HasConversion(decimalToText).IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();
        });

        modelBuilder.Entity<FxRateEntry>(entity =>
        {
            entity.ToTable("fx_rates");
            entity.HasKey(e => e.Currency);

            entity.Property(e => e.Currency).HasColumnName("currency").HasMaxLength(8).IsRequired();
            entity.Property(e => e.RateToPln).HasColumnName("rate_to_pln").HasConversion(decimalToText).IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();
        });

        modelBuilder.Entity<CashFlowItem>(entity =>
        {
            entity.ToTable("cash_flow_items");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(e => e.Year).HasColumnName("year").IsRequired();
            entity.Property(e => e.Month).HasColumnName("month").IsRequired();
            entity.Property(e => e.Kind).HasColumnName("kind").HasConversion<int>().IsRequired();
            entity.Property(e => e.Name).HasColumnName("name").HasMaxLength(128).IsRequired();
            entity.Property(e => e.Value).HasColumnName("value").HasConversion(decimalToText).IsRequired();
            entity.Property(e => e.LastEditedUtc).HasColumnName("last_edited_utc");
            entity.Property(e => e.ColorHex).HasColumnName("color_hex").HasMaxLength(16);
            entity.Property(e => e.SortOrder).HasColumnName("sort_order").IsRequired();

            entity.HasIndex(e => new { e.Kind, e.Year, e.Month, e.SortOrder })
                .HasDatabaseName("IX_cash_flow_items_period");
        });

        modelBuilder.Entity<SavingsGoal>(entity =>
        {
            entity.ToTable("savings_goals");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(e => e.Name).HasColumnName("name").HasMaxLength(128).IsRequired();
            entity.Property(e => e.TargetAmount).HasColumnName("target_amount").HasConversion(decimalToText).IsRequired();
            entity.Property(e => e.PeriodType).HasColumnName("period_type").HasConversion<int>().IsRequired();
            entity.Property(e => e.StartDate).HasColumnName("start_date").HasConversion(dateOnlyToIso);
            entity.Property(e => e.TargetDate).HasColumnName("target_date").HasConversion(dateOnlyToIso);
            entity.Property(e => e.ColorHex).HasColumnName("color_hex").HasMaxLength(16).IsRequired();
            entity.Property(e => e.Notes).HasColumnName("notes").HasMaxLength(256).IsRequired();
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => e.TargetDate).HasDatabaseName("IX_savings_goals_target_date");
        });

        modelBuilder.Entity<SavingsTransaction>(entity =>
        {
            entity.ToTable("savings_transactions");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(e => e.Date).HasColumnName("tx_date").HasConversion(dateOnlyToIso).IsRequired();
            entity.Property(e => e.Type).HasColumnName("tx_type").HasConversion<int>().IsRequired();
            entity.Property(e => e.Amount).HasColumnName("amount").HasConversion(decimalToText).IsRequired();
            entity.Property(e => e.GoalId).HasColumnName("goal_id").IsRequired();
            entity.Property(e => e.Notes).HasColumnName("notes").HasMaxLength(256).IsRequired();
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasOne<SavingsGoal>()
                .WithMany()
                .HasForeignKey(e => e.GoalId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.Date, e.Id }).HasDatabaseName("IX_savings_transactions_date");
            entity.HasIndex(e => e.GoalId).HasDatabaseName("IX_savings_transactions_goal_id");
        });
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

#nullable disable

namespace FinanceTracker.Core.Data.Migrations;

[DbContext(typeof(InvestmentsDbContext))]
partial class InvestmentsDbContextModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasAnnotation("ProductVersion", "8.0.11");

        modelBuilder.Entity("FinanceTracker.Core.Domain.CashFlowItem", b =>
        {
            b.Property<int>("Id")
                .ValueGeneratedOnAdd()
                .HasColumnType("INTEGER")
                .HasColumnName("id");

            b.Property<string>("ColorHex")
                .HasMaxLength(16)
                .HasColumnType("TEXT")
                .HasColumnName("color_hex");

            b.Property<int>("Kind")
                .HasColumnType("INTEGER")
                .HasColumnName("kind");

            b.Property<DateTime?>("LastEditedUtc")
                .HasColumnType("TEXT")
                .HasColumnName("last_edited_utc");

            b.Property<int>("Month")
                .HasColumnType("INTEGER")
                .HasColumnName("month");

            b.Property<string>("Name")
                .IsRequired()
                .HasMaxLength(128)
                .HasColumnType("TEXT")
                .HasColumnName("name");

            b.Property<int>("SortOrder")
                .HasColumnType("INTEGER")
                .HasColumnName("sort_order");

            b.Property<string>("Value")
                .IsRequired()
                .HasColumnType("TEXT")
                .HasColumnName("value");

            b.Property<int>("Year")
                .HasColumnType("INTEGER")
                .HasColumnName("year");

            b.HasKey("Id");

            b.HasIndex("Kind", "Year", "Month", "SortOrder")
                .HasDatabaseName("IX_cash_flow_items_period");

            b.ToTable("cash_flow_items", (string)null);
        });

        modelBuilder.Entity("FinanceTracker.Core.Domain.FxRateEntry", b =>
        {
            b.Property<string>("Currency")
                .HasMaxLength(8)
                .HasColumnType("TEXT")
                .HasColumnName("currency");

            b.Property<string>("RateToPln")
                .IsRequired()
                .HasColumnType("TEXT")
                .HasColumnName("rate_to_pln");

            b.Property<DateTime>("UpdatedAtUtc")
                .HasColumnType("TEXT")
                .HasColumnName("updated_at_utc");

            b.HasKey("Currency");

            b.ToTable("fx_rates", (string)null);
        });

        modelBuilder.Entity("FinanceTracker.Core.Domain.InvestmentTransaction", b =>
        {
            b.Property<int>("Id")
                .ValueGeneratedOnAdd()
                .HasColumnType("INTEGER")
                .HasColumnName("id");

            b.Property<int>("AssetClass")
                .HasColumnType("INTEGER")
                .HasColumnName("asset_class");

            b.Property<string>("Currency")
                .IsRequired()
                .HasMaxLength(8)
                .HasColumnType("TEXT")
                .HasColumnName("currency");

            b.Property<string>("Date")
                .IsRequired()
                .HasColumnType("TEXT")
                .HasColumnName("tx_date");

            b.Property<string>("ExchangeRateToPln")
                .IsRequired()
                .HasColumnType("TEXT")
                .HasColumnName("exchange_rate_to_pln");

            b.Property<string>("Fee")
                .IsRequired()
                .HasColumnType("TEXT")
                .HasColumnName("fee");

            b.Property<string>("Notes")
                .IsRequired()
                .HasMaxLength(256)
                .HasColumnType("TEXT")
                .HasColumnName("notes");

            b.Property<string>("Quantity")
                .IsRequired()
                .HasColumnType("TEXT")
                .HasColumnName("quantity");

            b.Property<string>("Tax")
                .IsRequired()
                .HasColumnType("TEXT")
                .HasColumnName("tax");

            b.Property<string>("Ticker")
                .IsRequired()
                .HasMaxLength(32)
                .HasColumnType("TEXT")
                .HasColumnName("ticker");

            b.Property<int>("Type")
                .HasColumnType("INTEGER")
                .HasColumnName("tx_type");

            b.Property<string>("UnitPrice")
                .IsRequired()
                .HasColumnType("TEXT")
                .HasColumnName("unit_price");

            b.HasKey("Id");

            b.HasIndex("Ticker")
                .HasDatabaseName("IX_investment_transactions_ticker");

            b.HasIndex("Date", "Id")
                .HasDatabaseName("IX_investment_transactions_date");

            b.ToTable("investment_transactions", (string)null);
        });

        modelBuilder.Entity("FinanceTracker.Core.Domain.MarketPriceEntry", b =>
        {
            b.Property<string>("Ticker")
                .HasMaxLength(32)
                .HasColumnType("TEXT")
                .HasColumnName("ticker");

            b.Property<string>("Currency")
                .IsRequired()
                .HasMaxLength(8)
                .HasColumnType("TEXT")
                .HasColumnName("currency");

            b.Property<bool>("IsManualOverride")
                .HasColumnType("INTEGER")
                .HasColumnName("is_manual_override");

            b.Property<string>("Price")
                .IsRequired()
                .HasColumnType("TEXT")
                .HasColumnName("price");

            b.Property<DateTime>("UpdatedAtUtc")
                .HasColumnType("TEXT")
                .HasColumnName("updated_at_utc");

            b.HasKey("Ticker");

            b.ToTable("market_prices", (string)null);
        });

        modelBuilder.Entity("FinanceTracker.Core.Domain.MarketPriceHistoryEntry", b =>
        {
            b.Property<string>("Ticker")
                .HasMaxLength(32)
                .HasColumnType("TEXT")
                .HasColumnName("ticker");

            b.Property<string>("PriceDate")
                .HasColumnType("TEXT")
                .HasColumnName("price_date");

            b.Property<string>("ClosePrice")
                .IsRequired()
                .HasColumnType("TEXT")
                .HasColumnName("close_price");

            b.Property<string>("Currency")
                .IsRequired()
                .HasMaxLength(8)
                .HasColumnType("TEXT")
                .HasColumnName("currency");

            b.HasKey("Ticker", "PriceDate");

            b.HasIndex("PriceDate")
                .HasDatabaseName("IX_market_price_history_price_date");

            b.ToTable("market_price_history", (string)null);
        });

        modelBuilder.Entity("FinanceTracker.Core.Domain.PolishBondTermsEntry", b =>
        {
            b.Property<string>("Ticker")
                .HasMaxLength(32)
                .HasColumnType("TEXT")
                .HasColumnName("ticker");

            b.Property<string>("FirstYearRatePercent")
                .IsRequired()
                .HasColumnType("TEXT")
                .HasColumnName("first_year_rate_percent");

            b.Property<string>("MarginPercent")
                .IsRequired()
                .HasColumnType("TEXT")
                .HasColumnName("margin_percent");

            b.Property<string>("ReferenceOrCpiPercent")
                .IsRequired()
                .HasColumnType("TEXT")
                .HasColumnName("reference_or_cpi_percent");

            b.Property<DateTime>("UpdatedAtUtc")
                .HasColumnType("TEXT")
                .HasColumnName("updated_at_utc");

            b.HasKey("Ticker");

            b.ToTable("polish_bond_terms", (string)null);
        });

        modelBuilder.Entity("FinanceTracker.Core.Domain.SavingsGoal", b =>
        {
            b.Property<int>("Id")
                .ValueGeneratedOnAdd()
                .HasColumnType("INTEGER")
                .HasColumnName("id");

            b.Property<string>("ColorHex")
                .IsRequired()
                .HasMaxLength(16)
                .HasColumnType("TEXT")
                .HasColumnName("color_hex");

            b.Property<DateTime>("CreatedAtUtc")
                .HasColumnType("TEXT")
                .HasColumnName("created_at_utc");

            b.Property<string>("Name")
                .IsRequired()
                .HasMaxLength(128)
                .HasColumnType("TEXT")
                .HasColumnName("name");

            b.Property<string>("Notes")
                .IsRequired()
                .HasMaxLength(256)
                .HasColumnType("TEXT")
                .HasColumnName("notes");

            b.Property<int>("PeriodType")
                .HasColumnType("INTEGER")
                .HasColumnName("period_type");

            b.Property<string>("StartDate")
                .HasColumnType("TEXT")
                .HasColumnName("start_date");

            b.Property<string>("TargetAmount")
                .IsRequired()
                .HasColumnType("TEXT")
                .HasColumnName("target_amount");

            b.Property<string>("TargetDate")
                .HasColumnType("TEXT")
                .HasColumnName("target_date");

            b.HasKey("Id");

            b.HasIndex("TargetDate")
                .HasDatabaseName("IX_savings_goals_target_date");

            b.ToTable("savings_goals", (string)null);
        });

        modelBuilder.Entity("FinanceTracker.Core.Domain.SavingsTransaction", b =>
        {
            b.Property<int>("Id")
                .ValueGeneratedOnAdd()
                .HasColumnType("INTEGER")
                .HasColumnName("id");

            b.Property<string>("Amount")
                .IsRequired()
                .HasColumnType("TEXT")
                .HasColumnName("amount");

            b.Property<DateTime>("CreatedAtUtc")
                .HasColumnType("TEXT")
                .HasColumnName("created_at_utc");

            b.Property<string>("Date")
                .IsRequired()
                .HasColumnType("TEXT")
                .HasColumnName("tx_date");

            b.Property<int>("GoalId")
                .HasColumnType("INTEGER")
                .HasColumnName("goal_id");

            b.Property<string>("Notes")
                .IsRequired()
                .HasMaxLength(256)
                .HasColumnType("TEXT")
                .HasColumnName("notes");

            b.Property<int>("Type")
                .HasColumnType("INTEGER")
                .HasColumnName("tx_type");

            b.HasKey("Id");

            b.HasIndex("GoalId")
                .HasDatabaseName("IX_savings_transactions_goal_id");

            b.HasIndex("Date", "Id")
                .HasDatabaseName("IX_savings_transactions_date");

            b.ToTable("savings_transactions", (string)null);
        });

        modelBuilder.Entity("FinanceTracker.Core.Domain.SavingsTransaction", b =>
        {
            b.HasOne("FinanceTracker.Core.Domain.SavingsGoal", null)
                .WithMany()
                .HasForeignKey("GoalId")
                .OnDelete(DeleteBehavior.Cascade)
                .IsRequired();
        });
    }
}


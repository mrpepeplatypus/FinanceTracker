using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanceTracker.Core.Data.Migrations;

[DbContext(typeof(InvestmentsDbContext))]
[Migration("20261230000000_AddMarketPriceHistoryAndPolishBonds")]
public partial class AddMarketPriceHistoryAndPolishBonds : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "market_price_history",
            columns: table => new
            {
                ticker = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                price_date = table.Column<string>(type: "TEXT", nullable: false),
                close_price = table.Column<string>(type: "TEXT", nullable: false),
                currency = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_market_price_history", x => new { x.ticker, x.price_date });
            });

        migrationBuilder.CreateTable(
            name: "polish_bond_terms",
            columns: table => new
            {
                ticker = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                first_year_rate_percent = table.Column<string>(type: "TEXT", nullable: false),
                margin_percent = table.Column<string>(type: "TEXT", nullable: false),
                reference_or_cpi_percent = table.Column<string>(type: "TEXT", nullable: false),
                updated_at_utc = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_polish_bond_terms", x => x.ticker);
            });

        migrationBuilder.CreateIndex(
            name: "IX_market_price_history_price_date",
            table: "market_price_history",
            column: "price_date");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "market_price_history");
        migrationBuilder.DropTable(name: "polish_bond_terms");
    }
}


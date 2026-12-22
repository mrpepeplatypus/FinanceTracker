using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanceTracker.Core.Data.Migrations;

[DbContext(typeof(InvestmentsDbContext))]
[Migration("20260101000000_InitialCreate")]
public partial class InitialCreate : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "fx_rates",
            columns: table => new
            {
                currency = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                rate_to_pln = table.Column<string>(type: "TEXT", nullable: false),
                updated_at_utc = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_fx_rates", x => x.currency);
            });

        migrationBuilder.CreateTable(
            name: "investment_transactions",
            columns: table => new
            {
                id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                tx_date = table.Column<string>(type: "TEXT", nullable: false),
                tx_type = table.Column<int>(type: "INTEGER", nullable: false),
                ticker = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                asset_class = table.Column<int>(type: "INTEGER", nullable: false),
                quantity = table.Column<string>(type: "TEXT", nullable: false),
                unit_price = table.Column<string>(type: "TEXT", nullable: false),
                currency = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                exchange_rate_to_pln = table.Column<string>(type: "TEXT", nullable: false),
                fee = table.Column<string>(type: "TEXT", nullable: false),
                tax = table.Column<string>(type: "TEXT", nullable: false),
                notes = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_investment_transactions", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "market_prices",
            columns: table => new
            {
                ticker = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                price = table.Column<string>(type: "TEXT", nullable: false),
                currency = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                updated_at_utc = table.Column<DateTime>(type: "TEXT", nullable: false),
                is_manual_override = table.Column<bool>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_market_prices", x => x.ticker);
            });

        migrationBuilder.CreateIndex(
            name: "IX_investment_transactions_date",
            table: "investment_transactions",
            columns: new[] { "tx_date", "id" });

        migrationBuilder.CreateIndex(
            name: "IX_investment_transactions_ticker",
            table: "investment_transactions",
            column: "ticker");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "fx_rates");
        migrationBuilder.DropTable(name: "investment_transactions");
        migrationBuilder.DropTable(name: "market_prices");
    }
}


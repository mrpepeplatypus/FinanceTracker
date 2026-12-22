using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanceTracker.Core.Data.Migrations;

[DbContext(typeof(InvestmentsDbContext))]
[Migration("20261222000000_AddCashFlowItems")]
public partial class AddCashFlowItems : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "cash_flow_items",
            columns: table => new
            {
                id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                year = table.Column<int>(type: "INTEGER", nullable: false),
                month = table.Column<int>(type: "INTEGER", nullable: false),
                kind = table.Column<int>(type: "INTEGER", nullable: false),
                name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                value = table.Column<string>(type: "TEXT", nullable: false),
                last_edited_utc = table.Column<DateTime>(type: "TEXT", nullable: true),
                color_hex = table.Column<string>(type: "TEXT", maxLength: 16, nullable: true),
                sort_order = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_cash_flow_items", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_cash_flow_items_period",
            table: "cash_flow_items",
            columns: new[] { "kind", "year", "month", "sort_order" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "cash_flow_items");
    }
}


using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanceTracker.Core.Data.Migrations;

[DbContext(typeof(InvestmentsDbContext))]
[Migration("20261224000000_AddSavingsTables")]
public partial class AddSavingsTables : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "savings_goals",
            columns: table => new
            {
                id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                target_amount = table.Column<string>(type: "TEXT", nullable: false),
                period_type = table.Column<int>(type: "INTEGER", nullable: false),
                start_date = table.Column<string>(type: "TEXT", nullable: false),
                target_date = table.Column<string>(type: "TEXT", nullable: false),
                color_hex = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                notes = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                created_at_utc = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_savings_goals", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "savings_transactions",
            columns: table => new
            {
                id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                tx_date = table.Column<string>(type: "TEXT", nullable: false),
                tx_type = table.Column<int>(type: "INTEGER", nullable: false),
                amount = table.Column<string>(type: "TEXT", nullable: false),
                goal_id = table.Column<int>(type: "INTEGER", nullable: true),
                notes = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                created_at_utc = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_savings_transactions", x => x.id);
                table.ForeignKey(
                    name: "FK_savings_transactions_savings_goals_goal_id",
                    column: x => x.goal_id,
                    principalTable: "savings_goals",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateIndex(
            name: "IX_savings_goals_target_date",
            table: "savings_goals",
            column: "target_date");

        migrationBuilder.CreateIndex(
            name: "IX_savings_transactions_date",
            table: "savings_transactions",
            columns: new[] { "tx_date", "id" });

        migrationBuilder.CreateIndex(
            name: "IX_savings_transactions_goal_id",
            table: "savings_transactions",
            column: "goal_id");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "savings_transactions");
        migrationBuilder.DropTable(name: "savings_goals");
    }
}


using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanceTracker.Core.Data.Migrations;

[DbContext(typeof(InvestmentsDbContext))]
[Migration("20261224010000_UpdateSavingsIndefiniteAndGoalOnly")]
public partial class UpdateSavingsIndefiniteAndGoalOnly : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // SQLite cannot alter column nullability or FK actions in place; rebuild both tables while keeping foreign_keys=ON valid.
        migrationBuilder.Sql(
            """
            CREATE TEMP TABLE _savings_tx_backup AS
            SELECT id, tx_date, tx_type, amount, goal_id, notes, created_at_utc
            FROM savings_transactions
            WHERE goal_id IS NOT NULL;

            DROP TABLE savings_transactions;

            CREATE TABLE savings_goals_new (
                id INTEGER NOT NULL CONSTRAINT PK_savings_goals PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL,
                target_amount TEXT NOT NULL,
                period_type INTEGER NOT NULL,
                start_date TEXT NULL,
                target_date TEXT NULL,
                color_hex TEXT NOT NULL,
                notes TEXT NOT NULL,
                created_at_utc TEXT NOT NULL
            );

            INSERT INTO savings_goals_new (id, name, target_amount, period_type, start_date, target_date, color_hex, notes, created_at_utc)
            SELECT id, name, target_amount, period_type, start_date, target_date, color_hex, notes, created_at_utc
            FROM savings_goals;

            DROP TABLE savings_goals;
            ALTER TABLE savings_goals_new RENAME TO savings_goals;
            CREATE INDEX IX_savings_goals_target_date ON savings_goals (target_date);

            CREATE TABLE savings_transactions (
                id INTEGER NOT NULL CONSTRAINT PK_savings_transactions PRIMARY KEY AUTOINCREMENT,
                tx_date TEXT NOT NULL,
                tx_type INTEGER NOT NULL,
                amount TEXT NOT NULL,
                goal_id INTEGER NOT NULL,
                notes TEXT NOT NULL,
                created_at_utc TEXT NOT NULL,
                CONSTRAINT FK_savings_transactions_savings_goals_goal_id FOREIGN KEY (goal_id) REFERENCES savings_goals (id) ON DELETE CASCADE
            );

            INSERT INTO savings_transactions (id, tx_date, tx_type, amount, goal_id, notes, created_at_utc)
            SELECT id, tx_date, tx_type, amount, goal_id, notes, created_at_utc
            FROM _savings_tx_backup
            WHERE goal_id IN (SELECT id FROM savings_goals);

            DROP TABLE _savings_tx_backup;

            CREATE INDEX IX_savings_transactions_date ON savings_transactions (tx_date, id);
            CREATE INDEX IX_savings_transactions_goal_id ON savings_transactions (goal_id);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            CREATE TEMP TABLE _savings_tx_backup AS
            SELECT id, tx_date, tx_type, amount, goal_id, notes, created_at_utc
            FROM savings_transactions;

            DROP TABLE savings_transactions;

            CREATE TABLE savings_goals_old (
                id INTEGER NOT NULL CONSTRAINT PK_savings_goals PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL,
                target_amount TEXT NOT NULL,
                period_type INTEGER NOT NULL,
                start_date TEXT NOT NULL,
                target_date TEXT NOT NULL,
                color_hex TEXT NOT NULL,
                notes TEXT NOT NULL,
                created_at_utc TEXT NOT NULL
            );

            INSERT INTO savings_goals_old (id, name, target_amount, period_type, start_date, target_date, color_hex, notes, created_at_utc)
            SELECT id, name, target_amount, period_type, COALESCE(start_date, '2026-01-01'), COALESCE(target_date, '2026-01-01'), color_hex, notes, created_at_utc
            FROM savings_goals;

            DROP TABLE savings_goals;
            ALTER TABLE savings_goals_old RENAME TO savings_goals;
            CREATE INDEX IX_savings_goals_target_date ON savings_goals (target_date);

            CREATE TABLE savings_transactions (
                id INTEGER NOT NULL CONSTRAINT PK_savings_transactions PRIMARY KEY AUTOINCREMENT,
                tx_date TEXT NOT NULL,
                tx_type INTEGER NOT NULL,
                amount TEXT NOT NULL,
                goal_id INTEGER NULL,
                notes TEXT NOT NULL,
                created_at_utc TEXT NOT NULL,
                CONSTRAINT FK_savings_transactions_savings_goals_goal_id FOREIGN KEY (goal_id) REFERENCES savings_goals (id) ON DELETE SET NULL
            );

            INSERT INTO savings_transactions (id, tx_date, tx_type, amount, goal_id, notes, created_at_utc)
            SELECT id, tx_date, tx_type, amount, goal_id, notes, created_at_utc
            FROM _savings_tx_backup;

            DROP TABLE _savings_tx_backup;

            CREATE INDEX IX_savings_transactions_date ON savings_transactions (tx_date, id);
            CREATE INDEX IX_savings_transactions_goal_id ON savings_transactions (goal_id);
            """);
    }
}

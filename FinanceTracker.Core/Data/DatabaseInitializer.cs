using System.Data;
using System.Runtime.CompilerServices;
using FinanceTracker.Core.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FinanceTracker.Core.Data;

public static class DatabaseInitializer
{
    private const string InitialMigrationId = "20260101000000_InitialCreate";
    private const string ProductVersion = "8.0.11";

    private sealed class InitializationGate
    {
        public SemaphoreSlim Lock { get; } = new(1, 1);
        public bool IsInitialized { get; set; }
        public string? DatabaseFilePath { get; set; }
    }

    private static readonly ConditionalWeakTable<DbContextOptions, InitializationGate> Gates = new();

    public static async Task InitializeAsync(
        InvestmentsDbContext db,
        CancellationToken cancellationToken = default)
    {
        var gate = Gates.GetOrCreateValue(db.Options);
        if (IsStillInitialized(gate))
        {
            return;
        }

        await gate.Lock.WaitAsync(cancellationToken);
        try
        {
            if (IsStillInitialized(gate))
            {
                return;
            }

            await RunInitializationAsync(db, cancellationToken);
            gate.DatabaseFilePath = TryResolveDatabaseFilePath(db);
            gate.IsInitialized = true;
        }
        finally
        {
            gate.Lock.Release();
        }
    }

    private static bool IsStillInitialized(InitializationGate gate) =>
        gate.IsInitialized && (gate.DatabaseFilePath is null || File.Exists(gate.DatabaseFilePath));

    private static string? TryResolveDatabaseFilePath(InvestmentsDbContext db)
    {
        if (db.Database.GetDbConnection() is not SqliteConnection sqliteConn)
        {
            return null;
        }

        string dataSource = sqliteConn.DataSource;
        if (string.IsNullOrWhiteSpace(dataSource) ||
            string.Equals(dataSource, ":memory:", StringComparison.OrdinalIgnoreCase) ||
            dataSource.StartsWith("file::memory:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(dataSource);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static async Task RunInitializationAsync(
        InvestmentsDbContext db,
        CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        bool shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            await ExecuteNonQueryAsync(connection, "PRAGMA journal_mode=WAL;", cancellationToken);
            await ExecuteNonQueryAsync(connection, "PRAGMA foreign_keys=ON;", cancellationToken);

            // Baseline pre-migration databases created with EnsureCreatedAsync so MigrateAsync can add newer tables.
            bool hasInitialTable = await TableExistsAsync(connection, "investment_transactions", cancellationToken);
            bool hasMigrationsHistory = await TableExistsAsync(connection, "__EFMigrationsHistory", cancellationToken);

            if (hasInitialTable && !hasMigrationsHistory)
            {
                await ExecuteNonQueryAsync(
                    connection,
                    "CREATE TABLE \"__EFMigrationsHistory\" (\"MigrationId\" TEXT NOT NULL CONSTRAINT \"PK___EFMigrationsHistory\" PRIMARY KEY, \"ProductVersion\" TEXT NOT NULL);",
                    cancellationToken);

                await using var insertCmd = connection.CreateCommand();
                insertCmd.CommandText =
                    "INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ($id, $ver);";

                var idParam = insertCmd.CreateParameter();
                idParam.ParameterName = "$id";
                idParam.Value = InitialMigrationId;
                insertCmd.Parameters.Add(idParam);

                var verParam = insertCmd.CreateParameter();
                verParam.ParameterName = "$ver";
                verParam.Value = ProductVersion;
                insertCmd.Parameters.Add(verParam);

                await insertCmd.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        finally
        {
            if (shouldClose && connection.State == ConnectionState.Open)
            {
                await connection.CloseAsync();
            }
        }

        await db.Database.MigrateAsync(cancellationToken);

        bool hasPlnRate = await db.FxRates.AnyAsync(r => r.Currency == "PLN", cancellationToken);
        if (!hasPlnRate)
        {
            db.FxRates.Add(new FxRateEntry
            {
                Currency = "PLN",
                RateToPln = 1m,
                UpdatedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private static async Task<bool> TableExistsAsync(
        System.Data.Common.DbConnection connection,
        string tableName,
        CancellationToken cancellationToken)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
        var param = cmd.CreateParameter();
        param.ParameterName = "$name";
        param.Value = tableName;
        cmd.Parameters.Add(param);

        object? result = await cmd.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt64(result) > 0;
    }

    private static async Task ExecuteNonQueryAsync(
        System.Data.Common.DbConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}


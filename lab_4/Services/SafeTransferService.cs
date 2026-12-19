using System.Data;
using Npgsql;

namespace Lab4.Api.Services;

/// <summary>
/// Захищений переказ: Read Committed + FOR NO KEY UPDATE у фіксованому порядку Id + lock_timeout.
/// </summary>
public class SafeTransferService
{
    // Верхня межа очікування блокування на рівні БД (має бути меншою за Command Timeout)
    private const int LockTimeoutMs = 3000;

    private readonly string _cs;
    public SafeTransferService(IConfiguration cfg) => _cs = cfg.GetConnectionString("Default")!;

    public async Task<TransferResult> TransferAsync(
        int fromId, int toId, decimal amount, int holdMs, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(_cs);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            await using (var cfg = new NpgsqlCommand("SELECT set_config('lock_timeout', @v, true)", conn, tx))
            {
                cfg.Parameters.AddWithValue("v", LockTimeoutMs.ToString());
                await cfg.ExecuteScalarAsync(ct);
            }

            var firstId = Math.Min(fromId, toId);
            var secondId = Math.Max(fromId, toId);

            var firstBalance = await TransferSql.ReadBalanceAsync(conn, tx, firstId, RowLock.ForNoKeyUpdate, ct);
            var secondBalance = await TransferSql.ReadBalanceAsync(conn, tx, secondId, RowLock.ForNoKeyUpdate, ct);

            if (firstBalance is null || secondBalance is null)
            {
                await tx.RollbackAsync(ct);
                return new(TransferStatus.NotFound, "Account not found");
            }

            var fromBalance = fromId == firstId ? firstBalance.Value : secondBalance.Value;
            if (fromBalance < amount)
            {
                await tx.RollbackAsync(ct);
                return new(TransferStatus.InsufficientFunds, "Insufficient funds", fromBalance);
            }

            if (holdMs > 0) await Task.Delay(holdMs, ct);

            await TransferSql.ExecAsync(conn, tx, TransferSql.Debit, ct,
                new NpgsqlParameter("a", amount), new NpgsqlParameter("id", fromId));
            await TransferSql.ExecAsync(conn, tx, TransferSql.Credit, ct,
                new NpgsqlParameter("a", amount), new NpgsqlParameter("id", toId));

            await tx.CommitAsync(ct);
            return new(TransferStatus.Ok, "Transfer completed", fromBalance - amount);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            return new(TransferStatus.LockTimeout, $"Lock wait exceeded {LockTimeoutMs} ms");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.DeadlockDetected)
        {
            return new(TransferStatus.Deadlock, ex.MessageText);
        }
    }
}
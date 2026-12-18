using Npgsql;

namespace Lab4.Api.Services;

/// <summary>Три вразливі реалізації переказу для демонстрації проблем.</summary>
public class VulnerableTransferService
{
    private readonly string _cs;
    public VulnerableTransferService(IConfiguration cfg) => _cs = cfg.GetConnectionString("Default")!;

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken ct)
    {
        var conn = new NpgsqlConnection(_cs);
        await conn.OpenAsync(ct);
        return conn;
    }
    
    public async Task<TransferResult> RaceAsync(
        int fromId, int toId, decimal amount, int delayMs, CancellationToken ct)
    {
        await using var conn = await OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct); // Read Committed

        // 1. Читаємо баланс без замка
        var balance = await TransferSql.ReadBalanceAsync(conn, tx, fromId, RowLock.None, ct);
        if (balance is null)
            return new(TransferStatus.NotFound, "Source account not found");

        // 2. Бізнес-логіка: у цьому вікні інший запит прочитає те саме значення
        await Task.Delay(delayMs, ct);

        if (balance < amount)
        {
            await tx.RollbackAsync(ct);
            return new(TransferStatus.InsufficientFunds, "Insufficient funds", balance);
        }

        // 3. Записуємо значення, обчислене зі СТАРОГО читання (звідси lost update)
        await TransferSql.ExecAsync(conn, tx, TransferSql.SetBalance, ct,
            new NpgsqlParameter("b", balance.Value - amount), new NpgsqlParameter("id", fromId));

        var credited = await TransferSql.ExecAsync(conn, tx, TransferSql.Credit, ct,
            new NpgsqlParameter("a", amount), new NpgsqlParameter("id", toId));
        if (credited == 0)
        {
            await tx.RollbackAsync(ct);
            return new(TransferStatus.NotFound, "Destination account not found");
        }

        await tx.CommitAsync(ct);
        return new(TransferStatus.Ok, "Transfer completed (race mode)", balance.Value - amount);
    }

    public async Task<TransferResult> ForUpdateAsync(
        int fromId, int toId, decimal amount, int holdMs, CancellationToken ct)
    {
        await using var conn = await OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var balance = await TransferSql.ReadBalanceAsync(conn, tx, fromId, RowLock.ForUpdate, ct);
        if (balance is null)
            return new(TransferStatus.NotFound, "Source account not found");

        if (balance < amount)
        {
            await tx.RollbackAsync(ct);
            return new(TransferStatus.InsufficientFunds, "Insufficient funds", balance);
        }

        await Task.Delay(holdMs, ct);

        await TransferSql.ExecAsync(conn, tx, TransferSql.Debit, ct,
            new NpgsqlParameter("a", amount), new NpgsqlParameter("id", fromId));
        var credited = await TransferSql.ExecAsync(conn, tx, TransferSql.Credit, ct,
            new NpgsqlParameter("a", amount), new NpgsqlParameter("id", toId));
        if (credited == 0)
        {
            await tx.RollbackAsync(ct);
            return new(TransferStatus.NotFound, "Destination account not found");
        }

        await tx.CommitAsync(ct);
        return new(TransferStatus.Ok, "Transfer completed (forupdate mode)", balance.Value - amount);
    }

    public async Task<TransferResult> DeadlockAsync(
        int fromId, int toId, decimal amount, int delayMs, CancellationToken ct)
    {
        await using var conn = await OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        try
        {
            var fromBalance = await TransferSql.ReadBalanceAsync(conn, tx, fromId, RowLock.ForUpdate, ct);
            if (fromBalance is null)
                return new(TransferStatus.NotFound, "Source account not found");

            await Task.Delay(delayMs, ct);

            var toBalance = await TransferSql.ReadBalanceAsync(conn, tx, toId, RowLock.ForUpdate, ct);
            if (toBalance is null)
            {
                await tx.RollbackAsync(ct);
                return new(TransferStatus.NotFound, "Destination account not found");
            }

            if (fromBalance < amount)
            {
                await tx.RollbackAsync(ct);
                return new(TransferStatus.InsufficientFunds, "Insufficient funds", fromBalance);
            }

            await TransferSql.ExecAsync(conn, tx, TransferSql.Debit, ct,
                new NpgsqlParameter("a", amount), new NpgsqlParameter("id", fromId));
            await TransferSql.ExecAsync(conn, tx, TransferSql.Credit, ct,
                new NpgsqlParameter("a", amount), new NpgsqlParameter("id", toId));

            await tx.CommitAsync(ct);
            return new(TransferStatus.Ok, "Transfer completed (deadlock mode)", fromBalance.Value - amount);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.DeadlockDetected)
        {
            return new(TransferStatus.Deadlock, ex.MessageText);
        }
    }
}
using System.Diagnostics;
using Npgsql;

namespace Lab4.Api.Services;

public record AccountDto(int Id, string OwnerName, decimal Balance);
public record AuditResult(long? Id, long ElapsedMs);

public class AccountService
{
    public const decimal InitialBalance = 1000m;
    private readonly string _cs;

    public AccountService(IConfiguration cfg) => _cs = cfg.GetConnectionString("Default")!;

    public async Task<(List<AccountDto> Accounts, decimal Total)> GetAllAsync(CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(_cs);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT \"Id\", \"OwnerName\", \"Balance\" FROM \"Accounts\" ORDER BY \"Id\"", conn);
        await using var r = await cmd.ExecuteReaderAsync(ct);

        var list = new List<AccountDto>();
        while (await r.ReadAsync(ct))
            list.Add(new AccountDto(r.GetInt32(0), r.GetString(1), r.GetDecimal(2)));
        return (list, list.Sum(a => a.Balance));
    }

    public async Task ResetAsync(CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(_cs);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        await using (var del = new NpgsqlCommand("DELETE FROM \"SecurityAuditLogs\"", conn, tx))
            await del.ExecuteNonQueryAsync(ct);

        await using (var upd = new NpgsqlCommand("UPDATE \"Accounts\" SET \"Balance\" = @b", conn, tx))
        {
            upd.Parameters.AddWithValue("b", InitialBalance);
            await upd.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    public async Task<AuditResult> AddAuditAsync(int accountId, string eventType, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(_cs);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO "SecurityAuditLogs" ("AccountId", "EventType", "CreatedAt")
            VALUES (@a, @e, now())
            RETURNING "Id"
            """, conn);
        cmd.Parameters.AddWithValue("a", accountId);
        cmd.Parameters.AddWithValue("e", eventType);

        var sw = Stopwatch.StartNew();
        try
        {
            var id = (long)(await cmd.ExecuteScalarAsync(ct))!;
            return new AuditResult(id, sw.ElapsedMilliseconds);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            return new AuditResult(null, sw.ElapsedMilliseconds); // такого рахунку немає
        }
    }
}
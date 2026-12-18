using Npgsql;

namespace Lab4.Api.Services;

public enum RowLock { None, ForUpdate, ForNoKeyUpdate }

public static class TransferSql
{
    private const string SelectPlain =
        "SELECT \"Balance\" FROM \"Accounts\" WHERE \"Id\" = @id";
    private const string SelectForUpdate =
        "SELECT \"Balance\" FROM \"Accounts\" WHERE \"Id\" = @id FOR UPDATE";
    private const string SelectForNoKeyUpdate =
        "SELECT \"Balance\" FROM \"Accounts\" WHERE \"Id\" = @id FOR NO KEY UPDATE";

    public const string SetBalance =
        "UPDATE \"Accounts\" SET \"Balance\" = @b WHERE \"Id\" = @id";
    public const string Debit =
        "UPDATE \"Accounts\" SET \"Balance\" = \"Balance\" - @a WHERE \"Id\" = @id";
    public const string Credit =
        "UPDATE \"Accounts\" SET \"Balance\" = \"Balance\" + @a WHERE \"Id\" = @id";

    public static async Task<decimal?> ReadBalanceAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, int id, RowLock rowLock, CancellationToken ct)
    {
        var sql = rowLock switch
        {
            RowLock.ForUpdate => SelectForUpdate,
            RowLock.ForNoKeyUpdate => SelectForNoKeyUpdate,
            _ => SelectPlain
        };
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        cmd.Parameters.AddWithValue("id", id);
        var value = await cmd.ExecuteScalarAsync(ct);
        return value is decimal d ? d : (decimal?)null;
    }

    public static async Task<int> ExecAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, string sql, CancellationToken ct,
        params NpgsqlParameter[] parameters)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        cmd.Parameters.AddRange(parameters);
        return await cmd.ExecuteNonQueryAsync(ct);
    }
}
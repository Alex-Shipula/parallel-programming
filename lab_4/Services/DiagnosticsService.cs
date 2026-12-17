using Npgsql;

namespace Lab4.Api.Services;

public class DiagnosticsService
{
    private readonly string _connectionString;

    public DiagnosticsService(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("Default")!;
    }

    // ---------- 1. Замки, черги очікування, блокувальники ----------

    public async Task<object> GetActivityAsync(CancellationToken ct)
    {
        await using var conn = await OpenAsync(ct);

        var sessions = await QueryAsync(conn, null, """
            SELECT a.pid, a.state, a.wait_event_type, a.wait_event,
                   (now() - a.xact_start)::text AS xact_age,
                   pg_blocking_pids(a.pid)      AS blocked_by,
                   left(a.query, 200)           AS query
            FROM pg_stat_activity a
            WHERE a.datname = current_database()
              AND a.backend_type = 'client backend'
              AND a.pid <> pg_backend_pid()
            ORDER BY a.xact_start NULLS LAST
            """, null, ct);

        var blockers = await QueryAsync(conn, null, """
            SELECT blocked.pid  AS blocked_pid,
                   blocked.wait_event_type,
                   blocked.wait_event,
                   left(blocked.query, 150) AS blocked_query,
                   blocker.pid  AS blocker_pid,
                   blocker.state AS blocker_state,
                   left(blocker.query, 150) AS blocker_last_query
            FROM pg_stat_activity blocked
            CROSS JOIN LATERAL unnest(pg_blocking_pids(blocked.pid)) AS b(pid)
            JOIN pg_stat_activity blocker ON blocker.pid = b.pid
            WHERE blocked.datname = current_database()
            """, null, ct);

        var locks = await QueryAsync(conn, null, """
            SELECT l.pid, l.locktype, l.mode, l.granted,
                   c.relname,
                   l.transactionid::text AS transactionid,
                   l.page, l.tuple
            FROM pg_locks l
            JOIN pg_stat_activity a ON a.pid = l.pid
            LEFT JOIN pg_class c ON c.oid = l.relation
            WHERE a.datname = current_database()
              AND l.pid <> pg_backend_pid()
              AND l.locktype IN ('relation', 'transactionid', 'tuple')
              AND (c.relname IS NULL OR c.relname NOT LIKE 'pg\_%')
            ORDER BY l.pid, l.locktype
            """, null, ct);

        return new { sessions, blockers, locks };
    }

    // ---------- 2. Фізична версійність рядків ----------

    public async Task<object> GetRowVersionsAsync(int page, int? accountId, CancellationToken ct)
    {
        await using var conn = await OpenAsync(ct);
        return await SnapshotAsync(conn, null, page, accountId, ct);
    }

    /// <summary>
    /// UPDATE без зміни значення все одно створює НОВУ версію рядка.
    /// Знімаємо стан сторінки: до, всередині транзакції, після коміту.
    /// </summary>
    public async Task<object?> RunMvccDemoAsync(int accountId, CancellationToken ct)
    {
        await using var conn = await OpenAsync(ct);

        var before = await SnapshotAsync(conn, null, 0, accountId, ct);

        await using var tx = await conn.BeginTransactionAsync(ct);

        var txid = (await QueryAsync(conn, tx, "SELECT pg_current_xact_id()::text AS txid", null, ct))[0]["txid"];

        await using (var cmd = new NpgsqlCommand(
            "UPDATE \"Accounts\" SET \"Balance\" = \"Balance\" WHERE \"Id\" = @id", conn, tx))
        {
            cmd.Parameters.AddWithValue("id", accountId);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0)
            {
                await tx.RollbackAsync(ct);
                return null;
            }
        }

        var duringTx = await SnapshotAsync(conn, tx, 0, accountId, ct);
        await tx.CommitAsync(ct);

        var afterCommit = await SnapshotAsync(conn, null, 0, accountId, ct);

        return new
        {
            updaterTransactionId = txid,
            hint = "Порівняй t_xmin/t_xmax/t_ctid та lp: стара версія отримує t_xmax = txid і t_ctid, що вказує на нову.",
            before,
            duringTransaction = duringTx,
            afterCommit
        };
    }

    // ---------- 3. Статистика мертвих кортежів та дедлоків ----------

    public async Task<object> GetStatsAsync(CancellationToken ct)
    {
        await using var conn = await OpenAsync(ct);

        var tables = await QueryAsync(conn, null, """
            SELECT relname, n_live_tup, n_dead_tup, n_tup_upd, n_tup_hot_upd,
                   last_vacuum::text AS last_vacuum,
                   last_autovacuum::text AS last_autovacuum
            FROM pg_stat_user_tables
            WHERE relname IN ('Accounts', 'ApiTokens', 'SecurityAuditLogs', 'Users')
            ORDER BY relname
            """, null, ct);

        var database = await QueryAsync(conn, null, """
            SELECT datname, deadlocks, xact_commit, xact_rollback
            FROM pg_stat_database
            WHERE datname = current_database()
            """, null, ct);

        return new { tables, database };
    }

    public async Task VacuumAccountsAsync(CancellationToken ct)
    {
        await using var conn = await OpenAsync(ct);
        // VACUUM не можна виконувати всередині транзакції; SQL константний
        await using var cmd = new NpgsqlCommand("VACUUM \"Accounts\"", conn);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // ---------- helpers ----------

    private async Task<object> SnapshotAsync(
        NpgsqlConnection conn, NpgsqlTransaction? tx, int page, int? accountId, CancellationToken ct)
    {
        var heapItems = await QueryAsync(conn, tx, """
            SELECT i.lp, i.lp_off, i.lp_flags,
                   i.t_xmin::text AS t_xmin,
                   i.t_xmax::text AS t_xmax,
                   i.t_ctid::text AS t_ctid,
                   i.t_infomask, i.t_infomask2,
                   f.raw_flags, f.combined_flags
            FROM heap_page_items(get_raw_page('"Accounts"', @page)) i
            LEFT JOIN LATERAL heap_tuple_infomask_flags(i.t_infomask, i.t_infomask2) f ON true
            ORDER BY i.lp
            """, p => p.AddWithValue("page", page), ct);

        var logical = await QueryAsync(conn, tx, """
            SELECT "Id", "OwnerName", "Balance",
                   xmin::text AS xmin, xmax::text AS xmax, ctid::text AS ctid
            FROM "Accounts"
            WHERE (@id::int IS NULL OR "Id" = @id)
            ORDER BY "Id"
            """, p => p.AddWithValue("id", (object?)accountId ?? DBNull.Value), ct);

        return new { heapPageItems = heapItems, visibleRows = logical };
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken ct)
    {
        var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        return conn;
    }

    private static async Task<List<Dictionary<string, object?>>> QueryAsync(
        NpgsqlConnection conn, NpgsqlTransaction? tx, string sql,
        Action<NpgsqlParameterCollection>? addParams, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        addParams?.Invoke(cmd.Parameters);

        var rows = new List<Dictionary<string, object?>>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var row = new Dictionary<string, object?>();
            for (var i = 0; i < reader.FieldCount; i++)
                row[reader.GetName(i)] = await reader.IsDBNullAsync(i, ct) ? null : reader.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }
}
using Lms.SharedKernel.Abstractions;
using Npgsql;

namespace Lms.Infrastructure.Locking;

/// <summary>Khoá phân tán bằng advisory lock của PostgreSQL. Khoá gắn với kết nối: mất kết nối (instance chết) thì tự nhả.</summary>
public sealed class PostgresDistributedLock(string connectionString) : IDistributedLock
{
    public async Task<IAsyncDisposable?> TryAcquireAsync(string key, CancellationToken ct = default)
    {
        var conn = await OpenAsync(ct);
        try
        {
            await using var cmd = Command(conn, "SELECT pg_try_advisory_lock(hashtextextended(@key, 0))", key);
            if (await cmd.ExecuteScalarAsync(ct) is true) return new Handle(conn, key);
        }
        catch { await conn.DisposeAsync(); throw; }
        await conn.DisposeAsync();
        return null;
    }

    public async Task<IAsyncDisposable> AcquireAsync(string key, CancellationToken ct = default)
    {
        var conn = await OpenAsync(ct);
        try
        {
            await using var cmd = Command(conn, "SELECT pg_advisory_lock(hashtextextended(@key, 0))", key);
            cmd.CommandTimeout = 30;
            await cmd.ExecuteNonQueryAsync(ct);
            return new Handle(conn, key);
        }
        catch { await conn.DisposeAsync(); throw; }
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken ct)
    {
        var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        return conn;
    }

    private static NpgsqlCommand Command(NpgsqlConnection conn, string sql, string key)
    {
        var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("key", "lms:" + key);
        return cmd;
    }

    private sealed class Handle(NpgsqlConnection conn, string key) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            // Nhả khoá tường minh vì kết nối được trả về pool chứ không đóng thật
            try
            {
                await using var cmd = Command(conn, "SELECT pg_advisory_unlock(hashtextextended(@key, 0))", key);
                await cmd.ExecuteScalarAsync();
            }
            finally { await conn.DisposeAsync(); }
        }
    }
}

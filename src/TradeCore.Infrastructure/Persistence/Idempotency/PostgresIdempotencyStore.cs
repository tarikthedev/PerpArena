using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using TradeCore.Application.Abstractions;
using TradeCore.Infrastructure.Persistence.Entities;

namespace TradeCore.Infrastructure.Persistence.Idempotency;

public sealed class PostgresIdempotencyStore : IIdempotencyStore
{
    private readonly TradeCoreDbContext _dbContext;
    private readonly IClock _clock;
    private readonly string _connectionString;

    public PostgresIdempotencyStore(
        TradeCoreDbContext dbContext,
        IConfiguration configuration,
        IClock clock)
    {
        _dbContext = dbContext;
        _clock = clock;
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
    }

    public string ComputeRequestHash(string canonicalPayload)
    {
        ArgumentNullException.ThrowIfNull(canonicalPayload);
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalPayload));
        return Convert.ToHexStringLower(hashBytes);
    }

    public async Task<IdempotencyAcquireResult> TryAcquireAsync(
        Guid accountId,
        string idempotencyKey,
        string requestHash,
        TimeSpan ttl,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var expiresAt = now.Add(ttl);
        var newId = Guid.CreateVersion7();

        // Use an independent connection so the lock/claim commits outside the caller's business transaction.
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var tx = await connection.BeginTransactionAsync(cancellationToken);

        int inserted;
        await using (var insertCmd = connection.CreateCommand())
        {
            insertCmd.Transaction = tx;
            insertCmd.CommandText = """
                INSERT INTO idempotency_records (id, account_id, idempotency_key, request_hash, status, created_at, expires_at)
                VALUES (@id, @accountId, @key, @hash, @status, @now, @expiresAt)
                ON CONFLICT (account_id, idempotency_key) DO NOTHING;
                """;
            insertCmd.Parameters.AddWithValue("id", newId);
            insertCmd.Parameters.AddWithValue("accountId", accountId);
            insertCmd.Parameters.AddWithValue("key", idempotencyKey);
            insertCmd.Parameters.AddWithValue("hash", requestHash);
            insertCmd.Parameters.AddWithValue("status", (short)IdempotencyStatus.InProgress);
            insertCmd.Parameters.AddWithValue("now", now);
            insertCmd.Parameters.AddWithValue("expiresAt", expiresAt);

            inserted = await insertCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        if (inserted == 1)
        {
            await tx.CommitAsync(cancellationToken);
            return new IdempotencyAcquireResult(IdempotencyAcquireStatus.Acquired, newId, null, null);
        }

        Guid existingId;
        string existingHash;
        IdempotencyStatus existingStatus;
        int? cachedStatusCode;
        string? cachedBody;

        await using (var selectCmd = connection.CreateCommand())
        {
            selectCmd.Transaction = tx;
            selectCmd.CommandText = """
                SELECT id, request_hash, status, http_status_code, response_body::text
                FROM idempotency_records
                WHERE account_id = @accountId AND idempotency_key = @key
                FOR UPDATE;
                """;
            selectCmd.Parameters.AddWithValue("accountId", accountId);
            selectCmd.Parameters.AddWithValue("key", idempotencyKey);

            await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                await tx.RollbackAsync(cancellationToken);
                return new IdempotencyAcquireResult(IdempotencyAcquireStatus.InProgress, null, null, null);
            }

            existingId = reader.GetGuid(0);
            existingHash = reader.GetString(1).Trim();
            existingStatus = (IdempotencyStatus)reader.GetInt16(2);
            cachedStatusCode = reader.IsDBNull(3) ? null : reader.GetInt32(3);
            cachedBody = reader.IsDBNull(4) ? null : reader.GetString(4);
        }

        if (existingStatus == IdempotencyStatus.Failed)
        {
            await using var reclaimCmd = connection.CreateCommand();
            reclaimCmd.Transaction = tx;
            reclaimCmd.CommandText = """
                UPDATE idempotency_records
                SET status = @status,
                    request_hash = @hash,
                    http_status_code = NULL,
                    response_body = NULL,
                    created_at = @now,
                    completed_at = NULL,
                    expires_at = @expiresAt
                WHERE id = @id;
                """;
            reclaimCmd.Parameters.AddWithValue("status", (short)IdempotencyStatus.InProgress);
            reclaimCmd.Parameters.AddWithValue("hash", requestHash);
            reclaimCmd.Parameters.AddWithValue("now", now);
            reclaimCmd.Parameters.AddWithValue("expiresAt", expiresAt);
            reclaimCmd.Parameters.AddWithValue("id", existingId);

            await reclaimCmd.ExecuteNonQueryAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            return new IdempotencyAcquireResult(IdempotencyAcquireStatus.Acquired, existingId, null, null);
        }

        await tx.CommitAsync(cancellationToken);

        if (!string.Equals(existingHash, requestHash, StringComparison.Ordinal))
        {
            return new IdempotencyAcquireResult(IdempotencyAcquireStatus.PayloadMismatch, existingId, null, null);
        }

        if (existingStatus == IdempotencyStatus.Completed)
        {
            return new IdempotencyAcquireResult(
                IdempotencyAcquireStatus.Replayed,
                existingId,
                cachedStatusCode,
                cachedBody);
        }

        return new IdempotencyAcquireResult(IdempotencyAcquireStatus.InProgress, existingId, null, null);
    }

    public async Task MarkCompletedAsync(
        Guid recordId,
        int statusCode,
        string responseBody,
        CancellationToken cancellationToken = default)
    {
        var completedAt = _clock.UtcNow;

        // Participates in the caller's active TradeCoreDbContext transaction for atomic completion.
        await _dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE idempotency_records
            SET status = {(short)IdempotencyStatus.Completed},
                http_status_code = {statusCode},
                response_body = CAST({responseBody} AS jsonb),
                completed_at = {completedAt}
            WHERE id = {recordId};
            """,
            cancellationToken);
    }

    public async Task MarkFailedAsync(Guid recordId, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            UPDATE idempotency_records
            SET status = @failedStatus
            WHERE id = @id AND status = @inProgressStatus;
            """;
        cmd.Parameters.Add("failedStatus", NpgsqlDbType.Smallint).Value = (short)IdempotencyStatus.Failed;
        cmd.Parameters.Add("id", NpgsqlDbType.Uuid).Value = recordId;
        cmd.Parameters.Add("inProgressStatus", NpgsqlDbType.Smallint).Value = (short)IdempotencyStatus.InProgress;

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}

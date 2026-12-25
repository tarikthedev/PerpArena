namespace TradeCore.Application.Abstractions;

public enum IdempotencyAcquireStatus
{
    Acquired = 1,
    Replayed = 2,
    InProgress = 3,
    PayloadMismatch = 4
}

public sealed record IdempotencyAcquireResult(
    IdempotencyAcquireStatus Status,
    Guid? RecordId,
    int? CachedStatusCode,
    string? CachedResponseBody);

public interface IIdempotencyStore
{
    string ComputeRequestHash(string canonicalPayload);

    Task<IdempotencyAcquireResult> TryAcquireAsync(
        Guid accountId,
        string idempotencyKey,
        string requestHash,
        TimeSpan ttl,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks an idempotency record completed within the current database transaction.
    /// </summary>
    Task MarkCompletedAsync(
        Guid recordId,
        int statusCode,
        string responseBody,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks an in-progress record as failed on an independent connection so retries can reclaim it.
    /// </summary>
    Task MarkFailedAsync(Guid recordId, CancellationToken cancellationToken = default);
}

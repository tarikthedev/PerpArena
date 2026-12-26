using System.Text.Json;
using PerpArena.Application.Abstractions;
using PerpArena.Infrastructure.Persistence.Entities;

namespace PerpArena.Infrastructure.Persistence.Outbox;

public sealed class PostgresOutboxWriter : IOutboxWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly PerpArenaDbContext _dbContext;

    public PostgresOutboxWriter(PerpArenaDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public void Enqueue(string eventType, string targetGroup, object payload, DateTimeOffset occurredAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetGroup);
        ArgumentNullException.ThrowIfNull(payload);

        var message = new OutboxMessage
        {
            Id = Guid.CreateVersion7(),
            EventType = eventType,
            TargetGroup = targetGroup,
            Payload = JsonSerializer.Serialize(payload, JsonOptions),
            OccurredAt = occurredAt,
            RetryCount = 0
        };

        _dbContext.OutboxMessages.Add(message);
    }
}

using System.Text.Json;
using TradeCore.Application.Abstractions;
using TradeCore.Infrastructure.Persistence.Entities;

namespace TradeCore.Infrastructure.Persistence.Outbox;

public sealed class PostgresOutboxWriter : IOutboxWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly TradeCoreDbContext _dbContext;

    public PostgresOutboxWriter(TradeCoreDbContext dbContext)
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

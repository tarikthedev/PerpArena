namespace TradeCore.Application.Abstractions;

public interface IOutboxWriter
{
    void Enqueue(string eventType, string targetGroup, object payload, DateTimeOffset occurredAt);
}

using System.Text.Json;

namespace TradeCore.Api.Realtime;

public sealed record RealtimeEventEnvelope(
    long SequenceNumber,
    string EventType,
    JsonElement Data);

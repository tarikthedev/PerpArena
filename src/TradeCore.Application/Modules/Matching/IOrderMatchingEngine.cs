namespace TradeCore.Application.Modules.Matching;

public sealed record MatchCycleResult(
    Guid InstrumentId,
    string Symbol,
    int TriggeredCount,
    int TradesExecuted,
    int RejectedCount,
    bool HasRemainingWork = true);

public interface IOrderMatchingEngine
{
    Task<MatchCycleResult> ProcessInstrumentAsync(Guid instrumentId, CancellationToken cancellationToken = default);
}

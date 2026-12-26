namespace PerpArena.Application.Abstractions;

public interface IMarketTickDispatcher
{
    ValueTask NotifyTickReceivedAsync(Guid instrumentId, CancellationToken cancellationToken = default);
}

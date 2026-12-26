namespace PerpArena.Application.Abstractions;

public interface IOrderMatchingNotifier
{
    ValueTask NotifyOrderPlacedAsync(Guid instrumentId, CancellationToken cancellationToken = default);
}

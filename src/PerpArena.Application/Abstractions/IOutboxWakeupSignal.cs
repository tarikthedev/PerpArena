namespace PerpArena.Application.Abstractions;

public interface IOutboxWakeupSignal
{
    void Signal();

    Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken);
}

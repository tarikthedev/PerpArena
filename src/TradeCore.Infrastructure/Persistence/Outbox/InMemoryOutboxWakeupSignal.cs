using System.Threading.Channels;
using TradeCore.Application.Abstractions;

namespace TradeCore.Infrastructure.Persistence.Outbox;

public sealed class InMemoryOutboxWakeupSignal : IOutboxWakeupSignal
{
    private readonly Channel<byte> _channel = Channel.CreateBounded<byte>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        SingleWriter = false,
        FullMode = BoundedChannelFullMode.DropWrite
    });

    public void Signal() => _channel.Writer.TryWrite(1);

    public async Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        try
        {
            if (await _channel.Reader.WaitToReadAsync(timeoutCts.Token))
            {
                while (_channel.Reader.TryRead(out _))
                {
                    // Drain coalesced wake-up signals.
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Expected polling fallback timeout.
        }
    }
}

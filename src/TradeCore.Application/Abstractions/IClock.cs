namespace TradeCore.Application.Abstractions;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

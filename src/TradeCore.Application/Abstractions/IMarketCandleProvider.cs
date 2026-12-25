using TradeCore.Application.Modules.MarketData;
using TradeCore.Domain.MarketData;

namespace TradeCore.Application.Abstractions;

public interface IMarketCandleProvider
{
    Task<(IReadOnlyList<MarketCandleDto> Candles, string Source)> GetCandlesAsync(
        Instrument instrument,
        string interval,
        int limit,
        CancellationToken cancellationToken = default);
}

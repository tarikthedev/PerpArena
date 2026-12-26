using PerpArena.Application.Modules.MarketData;
using PerpArena.Domain.MarketData;

namespace PerpArena.Application.Abstractions;

public interface IMarketCandleProvider
{
    Task<(IReadOnlyList<MarketCandleDto> Candles, string Source)> GetCandlesAsync(
        Instrument instrument,
        string interval,
        int limit,
        CancellationToken cancellationToken = default);
}

using PerpArena.Domain.Common;

namespace PerpArena.Application.Modules.MarketData;

public interface IInstrumentService
{
    Task<Result<IReadOnlyList<InstrumentResponse>>> GetAllActiveAsync(CancellationToken cancellationToken = default);

    Task<Result<InstrumentResponse>> GetBySymbolAsync(string symbol, CancellationToken cancellationToken = default);

    Task<Result<InstrumentCandlesResponse>> GetCandlesAsync(
        string symbol,
        string interval,
        int limit,
        CancellationToken cancellationToken = default);
}

using PerpArena.Domain.MarketData;

namespace PerpArena.Application.Abstractions;

public interface IInstrumentRepository
{
    Task<IReadOnlyList<Instrument>> GetAllActiveAsync(CancellationToken cancellationToken = default);

    Task<Instrument?> GetBySymbolAsync(string normalizedSymbol, CancellationToken cancellationToken = default);

    Task<Instrument?> GetByIdAsync(Guid instrumentId, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, string>> GetSymbolsByIdsAsync(
        IEnumerable<Guid> instrumentIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, Instrument>> GetByIdsAsync(
        IEnumerable<Guid> instrumentIds,
        CancellationToken cancellationToken = default);
}

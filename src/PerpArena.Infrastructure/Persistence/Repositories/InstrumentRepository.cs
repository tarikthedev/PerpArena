using Microsoft.EntityFrameworkCore;
using PerpArena.Application.Abstractions;
using PerpArena.Domain.MarketData;

namespace PerpArena.Infrastructure.Persistence.Repositories;

public sealed class InstrumentRepository : IInstrumentRepository
{
    private readonly PerpArenaDbContext _dbContext;

    public InstrumentRepository(PerpArenaDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<Instrument>> GetAllActiveAsync(CancellationToken cancellationToken = default) =>
        await _dbContext.Instruments
            .AsNoTracking()
            .Where(i => i.IsActive)
            .OrderBy(i => i.Id)
            .ToListAsync(cancellationToken);

    public Task<Instrument?> GetBySymbolAsync(string normalizedSymbol, CancellationToken cancellationToken = default) =>
        _dbContext.Instruments
            .AsNoTracking()
            .SingleOrDefaultAsync(i => i.Symbol == normalizedSymbol, cancellationToken);

    public Task<Instrument?> GetByIdAsync(Guid instrumentId, CancellationToken cancellationToken = default) =>
        _dbContext.Instruments
            .AsNoTracking()
            .SingleOrDefaultAsync(i => i.Id == instrumentId, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, string>> GetSymbolsByIdsAsync(
        IEnumerable<Guid> instrumentIds,
        CancellationToken cancellationToken = default)
    {
        var ids = instrumentIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<Guid, string>();
        }

        return await _dbContext.Instruments
            .AsNoTracking()
            .Where(i => ids.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => i.Symbol, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, Instrument>> GetByIdsAsync(
        IEnumerable<Guid> instrumentIds,
        CancellationToken cancellationToken = default)
    {
        var ids = instrumentIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<Guid, Instrument>();
        }

        return await _dbContext.Instruments
            .AsNoTracking()
            .Where(i => ids.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, cancellationToken);
    }
}

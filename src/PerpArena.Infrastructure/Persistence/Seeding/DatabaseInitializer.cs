using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PerpArena.Application.Abstractions;
using PerpArena.Domain.MarketData;

namespace PerpArena.Infrastructure.Persistence.Seeding;

public sealed class DatabaseInitializer
{
    private static readonly HashSet<string> DeprecatedSymbols = new(StringComparer.OrdinalIgnoreCase)
    {
        "TONUSDT"
    };

    private static readonly IReadOnlyList<SeedInstrumentDefinition> DefaultInstruments =
    [
        new(Guid.Parse("01940000-0000-7000-8000-000000000001"), "BTCUSDT",  "BTCUSDT",  "Bitcoin Perpetual",       0.10m,    0.001m, 0.001m, 1_000m,      0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000002"), "ETHUSDT",  "ETHUSDT",  "Ethereum Perpetual",      0.01m,    0.001m, 0.001m, 10_000m,     0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000003"), "SOLUSDT",  "SOLUSDT",  "Solana Perpetual",        0.01m,    0.01m,  0.01m,  100_000m,    0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000004"), "BNBUSDT",  "BNBUSDT",  "BNB Perpetual",           0.01m,    0.01m,  0.01m,  50_000m,     0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000005"), "XRPUSDT",  "XRPUSDT",  "XRP Perpetual",           0.0001m,  1m,     1m,     5_000_000m,  0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000006"), "DOGEUSDT", "DOGEUSDT", "Dogecoin Perpetual",      0.00001m, 1m,     1m,     10_000_000m, 0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000007"), "ADAUSDT",  "ADAUSDT",  "Cardano Perpetual",       0.0001m,  1m,     1m,     5_000_000m,  0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000008"), "AVAXUSDT", "AVAXUSDT", "Avalanche Perpetual",     0.001m,   0.1m,   0.1m,   500_000m,    0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000009"), "LINKUSDT", "LINKUSDT", "Chainlink Perpetual",     0.001m,   0.1m,   0.1m,   500_000m,    0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000010"), "SUIUSDT",  "SUIUSDT",  "Sui Perpetual",           0.0001m,  1m,     1m,     5_000_000m,  0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000021"), "HYPEUSDT", "HYPEUSDT", "Hyperliquid Perpetual",   0.001m,   0.01m,  0.01m,  200_000m,    0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000012"), "DOTUSDT",  "DOTUSDT",  "Polkadot Perpetual",      0.001m,   0.1m,   0.1m,   1_000_000m,  0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000013"), "LTCUSDT",  "LTCUSDT",  "Litecoin Perpetual",      0.01m,    0.01m,  0.01m,  100_000m,    0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000014"), "NEARUSDT", "NEARUSDT", "NEAR Protocol Perpetual", 0.001m,   1m,     1m,     2_000_000m,  0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000015"), "ARBUSDT",  "ARBUSDT",  "Arbitrum Perpetual",      0.0001m,  1m,     1m,     5_000_000m,  0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000016"), "OPUSDT",   "OPUSDT",   "Optimism Perpetual",      0.0001m,  0.1m,   0.1m,   2_000_000m,  0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000017"), "UNIUSDT",  "UNIUSDT",  "Uniswap Perpetual",       0.001m,   0.1m,   0.1m,   1_000_000m,  0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000018"), "APTUSDT",  "APTUSDT",  "Aptos Perpetual",         0.001m,   0.1m,   0.1m,   1_000_000m,  0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000019"), "INJUSDT",  "INJUSDT",  "Injective Perpetual",     0.001m,   0.1m,   0.1m,   500_000m,    0.0004m, 20, 0.005m),
        new(Guid.Parse("01940000-0000-7000-8000-000000000020"), "ATOMUSDT", "ATOMUSDT", "Cosmos Perpetual",        0.001m,   0.1m,   0.1m,   1_000_000m,  0.0004m, 20, 0.005m)
    ];

    private readonly PerpArenaDbContext _dbContext;
    private readonly IClock _clock;
    private readonly ILogger<DatabaseInitializer> _logger;

    public DatabaseInitializer(
        PerpArenaDbContext dbContext,
        IClock clock,
        ILogger<DatabaseInitializer> logger)
    {
        _dbContext = dbContext;
        _clock = clock;
        _logger = logger;
    }

    public async Task MigrateAndSeedAsync(CancellationToken cancellationToken = default)
    {
        await _dbContext.Database.MigrateAsync(cancellationToken);
        await SeedInstrumentsAsync(cancellationToken);
    }

    public async Task SeedInstrumentsAsync(CancellationToken cancellationToken = default)
    {
        var existingInstruments = await _dbContext.Instruments
            .ToListAsync(cancellationToken);

        var existingBySymbol = existingInstruments
            .ToDictionary(i => i.Symbol, StringComparer.OrdinalIgnoreCase);

        var now = _clock.UtcNow;
        var added = 0;
        var updated = 0;
        var deactivated = 0;

        foreach (var existing in existingInstruments)
        {
            if (DeprecatedSymbols.Contains(existing.Symbol) && existing.IsActive)
            {
                existing.Deactivate();
                deactivated++;
            }
        }

        foreach (var def in DefaultInstruments)
        {
            if (existingBySymbol.TryGetValue(def.Symbol, out var existing))
            {
                if (existing.FeeRate == 0m && def.FeeRate > 0m)
                {
                    var updateResult = existing.UpdateFeeRate(def.FeeRate);
                    if (updateResult.IsFailure)
                    {
                        throw new InvalidOperationException(
                            $"Failed to update fee rate for '{def.Symbol}': {updateResult.Error.Code} - {updateResult.Error.Message}");
                    }

                    updated++;
                }

                continue;
            }

            var result = Instrument.Create(
                def.Id,
                def.Symbol,
                def.ExternalSymbol,
                def.Name,
                AssetType.Perpetual,
                "USD",
                def.TickSize,
                def.LotSize,
                def.MinQuantity,
                def.MaxQuantity,
                def.FeeRate,
                now,
                def.MaxLeverage,
                def.MaintenanceMarginRate);

            if (result.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Seed instrument '{def.Symbol}' is invalid: {result.Error.Code} - {result.Error.Message}");
            }

            _dbContext.Instruments.Add(result.Value);
            added++;
        }

        if (added > 0 || updated > 0 || deactivated > 0)
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
            if (added > 0)
            {
                _logger.LogInformation("Seeded {Count} live-feed USD-M Perpetual Futures instruments.", added);
            }

            if (updated > 0)
            {
                _logger.LogInformation("Updated commission fee rate to 0.04% on {Count} existing instruments.", updated);
            }

            if (deactivated > 0)
            {
                _logger.LogInformation("Deactivated {Count} deprecated/settling instruments.", deactivated);
            }
        }
    }

    private sealed record SeedInstrumentDefinition(
        Guid Id,
        string Symbol,
        string ExternalSymbol,
        string Name,
        decimal TickSize,
        decimal LotSize,
        decimal MinQuantity,
        decimal MaxQuantity,
        decimal FeeRate,
        int MaxLeverage,
        decimal MaintenanceMarginRate);
}

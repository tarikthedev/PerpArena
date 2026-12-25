using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TradeCore.Application.Abstractions;
using TradeCore.Application.Options;
using TradeCore.Infrastructure.MarketData;
using TradeCore.Infrastructure.Matching;
using TradeCore.Infrastructure.Persistence;
using TradeCore.Infrastructure.Persistence.Idempotency;
using TradeCore.Infrastructure.Persistence.Locking;
using TradeCore.Infrastructure.Persistence.Outbox;
using TradeCore.Infrastructure.Persistence.Repositories;
using TradeCore.Infrastructure.Persistence.Seeding;
using TradeCore.Infrastructure.Realtime;
using TradeCore.Infrastructure.Security;
using TradeCore.Infrastructure.Time;

namespace TradeCore.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<TradingOptions>(configuration.GetSection(TradingOptions.SectionName));
        services.Configure<MarketDataOptions>(configuration.GetSection(MarketDataOptions.SectionName));
        services.Configure<OutboxOptions>(configuration.GetSection(OutboxOptions.SectionName));
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .Validate(
                opts => !string.IsNullOrWhiteSpace(opts.SigningKey) && System.Text.Encoding.UTF8.GetByteCount(opts.SigningKey) >= 32,
                "Jwt:SigningKey must be configured and at least 32 bytes long.")
            .ValidateOnStart();

        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IPasswordHasher, Argon2PasswordHasher>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddSingleton<IMarketDataProvider, InMemoryMarketDataProvider>();
        services.AddSingleton<IMarketCandleProvider, HybridMarketCandleProvider>();
        services.AddSingleton<IOutboxWakeupSignal, InMemoryOutboxWakeupSignal>();
        services.AddSingleton<ISocialPresenceTracker, InMemorySocialPresenceTracker>();
        services.TryAddSingleton<IRealtimeEventPublisher, NoOpRealtimeEventPublisher>();

        services.AddSingleton<SymbolPartitionedMatchingHost>();
        services.AddSingleton<IOrderMatchingNotifier>(sp => sp.GetRequiredService<SymbolPartitionedMatchingHost>());
        services.AddSingleton<IMarketTickDispatcher>(sp => sp.GetRequiredService<SymbolPartitionedMatchingHost>());
        services.AddHostedService(sp => sp.GetRequiredService<SymbolPartitionedMatchingHost>());
        services.AddHostedService<BinanceWebSocketMarketDataFeed>();
        services.AddHostedService<OutboxDispatcherWorker>();
        services.AddHostedService<MarketQuoteBroadcastWorker>();
        services.AddHostedService<SocialLeaderboardBroadcastWorker>();

        services.AddDbContext<TradeCoreDbContext>((sp, options) =>
        {
            var cfg = sp.GetRequiredService<IConfiguration>();
            var connectionString = ConnectionStringNormalizer.Normalize(
                cfg.GetConnectionString("DefaultConnection"),
                cfg["DATABASE_URL"]);

            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsAssembly(typeof(TradeCoreDbContext).Assembly.FullName));
        });

        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<TradeCoreDbContext>());
        services.AddScoped<ITransactionRunner, TransactionRunner>();
        services.AddScoped<IRowLocker, PostgresRowLocker>();
        services.AddScoped<IIdempotencyStore, PostgresIdempotencyStore>();
        services.AddScoped<IOutboxWriter, PostgresOutboxWriter>();
        services.AddScoped<IAuthRepository, AuthRepository>();
        services.AddScoped<IAccountRepository, AccountRepository>();
        services.AddScoped<IInstrumentRepository, InstrumentRepository>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<IMatchingRepository, MatchingRepository>();
        services.AddScoped<IPortfolioRepository, PortfolioRepository>();
        services.AddScoped<ISocialRepository, SocialRepository>();
        services.AddScoped<IAnalyticsRepository, AnalyticsRepository>();
        services.AddScoped<DatabaseInitializer>();

        services.AddHealthChecks()
            .AddCheck<PostgresHealthCheck>("postgresql", tags: ["ready"]);

        return services;
    }
}

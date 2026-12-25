using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace TradeCore.Infrastructure.Persistence;

public sealed class TradeCoreDbContextFactory : IDesignTimeDbContextFactory<TradeCoreDbContext>
{
    private const string DefaultConnectionString =
        "Host=localhost;Port=5432;Database=tradecore;Username=tradecore;Password=tradecore_dev_password";

    public TradeCoreDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("TRADECORE_DESIGNTIME_CONNECTION")
            ?? DefaultConnectionString;

        var optionsBuilder = new DbContextOptionsBuilder<TradeCoreDbContext>();
        optionsBuilder.UseNpgsql(connectionString, npgsql =>
            npgsql.MigrationsAssembly(typeof(TradeCoreDbContext).Assembly.FullName));

        return new TradeCoreDbContext(optionsBuilder.Options);
    }
}

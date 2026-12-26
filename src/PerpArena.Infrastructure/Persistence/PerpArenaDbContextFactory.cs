using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PerpArena.Infrastructure.Persistence;

public sealed class PerpArenaDbContextFactory : IDesignTimeDbContextFactory<PerpArenaDbContext>
{
    private const string DefaultConnectionString =
        "Host=localhost;Port=5432;Database=perparena;Username=perparena;Password=perparena_dev_password";

    public PerpArenaDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("PERPARENA_DESIGNTIME_CONNECTION")
            ?? DefaultConnectionString;

        var optionsBuilder = new DbContextOptionsBuilder<PerpArenaDbContext>();
        optionsBuilder.UseNpgsql(connectionString, npgsql =>
            npgsql.MigrationsAssembly(typeof(PerpArenaDbContext).Assembly.FullName));

        return new PerpArenaDbContext(optionsBuilder.Options);
    }
}

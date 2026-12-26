using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using PerpArena.Infrastructure.Persistence.Seeding;
using Xunit;

namespace PerpArena.IntegrationTests.Infrastructure;

public sealed class ApiWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgresContainer = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("perparena_tests")
        .WithUsername("perparena")
        .WithPassword("perparena_test_password")
        .Build();

    public async Task InitializeAsync()
    {
        await _postgresContainer.StartAsync();

        using var scope = Services.CreateScope();
        var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
        await initializer.MigrateAndSeedAsync();
    }

    public new Task DisposeAsync() => _postgresContainer.DisposeAsync().AsTask();

    public AsyncServiceScope CreateAsyncScope() => Services.CreateAsyncScope();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, configBuilder) =>
        {
            configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = _postgresContainer.GetConnectionString(),
                ["Database:AutoMigrateAndSeedOnStartup"] = "false",
                ["MarketData:Mode"] = "Manual",
                ["MarketData:EnableMatchingHost"] = "true"
            });
        });
    }
}

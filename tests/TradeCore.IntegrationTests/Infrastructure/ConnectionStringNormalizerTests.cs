using Npgsql;
using Shouldly;
using TradeCore.Infrastructure.Persistence;
using Xunit;

namespace TradeCore.IntegrationTests.Infrastructure;

public sealed class ConnectionStringNormalizerTests
{
    [Fact]
    public void Normalize_ShouldConvertPostgresUriWithEncodedPasswordAndSslMode()
    {
        const string uri = "postgresql://neondb_owner:p%40ss%3A123@ep-demo.eu-central-1.aws.neon.tech:5432/neondb?sslmode=require&channel_binding=require";

        var normalized = ConnectionStringNormalizer.Normalize(
            "Host=localhost;Port=5432;Database=tradecore;Username=tradecore;Password=dev",
            uri);

        var parsed = new NpgsqlConnectionStringBuilder(normalized);
        parsed.Host.ShouldBe("ep-demo.eu-central-1.aws.neon.tech");
        parsed.Port.ShouldBe(5432);
        parsed.Database.ShouldBe("neondb");
        parsed.Username.ShouldBe("neondb_owner");
        parsed.Password.ShouldBe("p@ss:123");
        parsed.SslMode.ShouldBe(SslMode.Require);
    }

    [Fact]
    public void Normalize_ShouldPreferExplicitNonLocalConnectionString()
    {
        const string explicitCs = "Host=prod-db.internal;Port=5432;Database=perparena;Username=app;Password=secret";
        const string databaseUrl = "postgresql://ignored:ignored@example.com/db";

        var result = ConnectionStringNormalizer.Normalize(explicitCs, databaseUrl);

        result.ShouldBe(explicitCs);
    }

    [Fact]
    public void Normalize_ShouldPassThroughStandardKeyValueStringWhenNoDatabaseUrl()
    {
        const string local = "Host=localhost;Port=5432;Database=tradecore;Username=tradecore;Password=dev";

        var result = ConnectionStringNormalizer.Normalize(local, null);

        result.ShouldBe(local);
    }
}

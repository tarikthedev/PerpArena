namespace TradeCore.Api.Security;

public static class RateLimitPolicies
{
    public const string Auth = "auth";
    public const string Trading = "trading";
}

public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public bool Enabled { get; init; } = true;

    public int AuthPermitLimit { get; init; } = 30;

    public int AuthWindowSeconds { get; init; } = 60;

    public int TradingTokenLimit { get; init; } = 60;

    public int TradingReplenishPerPeriod { get; init; } = 30;

    public int TradingReplenishmentPeriodSeconds { get; init; } = 10;
}

public sealed class CorsOptions
{
    public const string SectionName = "Cors";
    public const string PolicyName = "TradeCoreCors";

    public string[] AllowedOrigins { get; init; } = [];
}

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    public bool AutoMigrateAndSeedOnStartup { get; init; }
}

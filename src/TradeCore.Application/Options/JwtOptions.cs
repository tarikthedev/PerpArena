namespace TradeCore.Application.Options;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; init; } = "TradeCoreEngine";

    public string Audience { get; init; } = "TradeCoreEngine.Clients";

    public string SigningKey { get; init; } = string.Empty;

    public int AccessTokenExpiryMinutes { get; init; } = 15;

    public int RefreshTokenExpiryDays { get; init; } = 14;
}

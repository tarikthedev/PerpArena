namespace PerpArena.Application.Options;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; init; } = "PerpArena";

    public string Audience { get; init; } = "PerpArena.Clients";

    public string SigningKey { get; init; } = string.Empty;

    public int AccessTokenExpiryMinutes { get; init; } = 15;

    public int RefreshTokenExpiryDays { get; init; } = 14;
}

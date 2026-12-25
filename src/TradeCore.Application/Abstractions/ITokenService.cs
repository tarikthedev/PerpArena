namespace TradeCore.Application.Abstractions;

public sealed record AccessTokenResult(string Token, DateTimeOffset ExpiresAt, Guid JwtId);

public sealed record GeneratedRefreshToken(string RawToken, string TokenHash, DateTimeOffset ExpiresAt);

public interface ITokenService
{
    AccessTokenResult GenerateAccessToken(Guid userId, Guid accountId, string email, string securityStamp);

    GeneratedRefreshToken GenerateRefreshToken();

    string HashRefreshToken(string rawToken);
}

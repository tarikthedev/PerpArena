namespace PerpArena.Application.Modules.Auth;

public sealed record RegisterRequest(string Email, string Password);

public sealed record LoginRequest(string Email, string Password);

public sealed record RefreshTokenRequest(string RefreshToken);

public sealed record LogoutRequest(string RefreshToken);

public sealed record AuthUserDto(
    Guid UserId,
    Guid AccountId,
    string Email,
    string Currency,
    decimal AvailableBalance,
    decimal ReservedBalance,
    decimal PositionMargin,
    int DefaultLeverage);

public sealed record AuthResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    AuthUserDto User);

public sealed record CurrentUserProfileResponse(
    Guid UserId,
    Guid AccountId,
    string Email,
    string Currency,
    decimal AvailableBalance,
    decimal ReservedBalance,
    decimal PositionMargin,
    decimal TotalBalance,
    int DefaultLeverage,
    DateTimeOffset CreatedAt);

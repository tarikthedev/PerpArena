using TradeCore.Domain.Common;

namespace TradeCore.Application.Modules.Auth;

public interface IAuthService
{
    Task<Result<AuthResponse>> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default);

    Task<Result<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);

    Task<Result<AuthResponse>> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default);

    Task<Result> LogoutAsync(LogoutRequest request, CancellationToken cancellationToken = default);

    Task<Result<CurrentUserProfileResponse>> GetCurrentProfileAsync(CancellationToken cancellationToken = default);
}

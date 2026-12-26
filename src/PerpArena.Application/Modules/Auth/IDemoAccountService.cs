using PerpArena.Domain.Common;

namespace PerpArena.Application.Modules.Auth;

public interface IDemoAccountService
{
    Task<Result<AuthResponse>> LoginDemoAsync(CancellationToken cancellationToken = default);

    Task CleanupDemoSessionAsync(Guid userId, Guid accountId, CancellationToken cancellationToken = default);
}

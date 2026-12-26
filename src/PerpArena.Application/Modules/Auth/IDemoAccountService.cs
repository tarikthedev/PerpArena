using PerpArena.Domain.Common;

namespace PerpArena.Application.Modules.Auth;

public interface IDemoAccountService
{
    Task<Result<AuthResponse>> LoginDemoAsync(CancellationToken cancellationToken = default);
}

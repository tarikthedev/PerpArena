using TradeCore.Application.Abstractions;

namespace TradeCore.Api.Security;

public sealed class HttpCurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public HttpCurrentUser(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public bool IsAuthenticated
    {
        get
        {
            var user = _httpContextAccessor.HttpContext?.User;
            return user?.Identity?.IsAuthenticated == true
                && TryReadGuidClaim(user, "sub", out _)
                && TryReadGuidClaim(user, "account_id", out _);
        }
    }

    public Guid UserId
    {
        get
        {
            var user = _httpContextAccessor.HttpContext?.User;
            return user is not null && TryReadGuidClaim(user, "sub", out var userId)
                ? userId
                : Guid.Empty;
        }
    }

    public Guid AccountId
    {
        get
        {
            var user = _httpContextAccessor.HttpContext?.User;
            return user is not null && TryReadGuidClaim(user, "account_id", out var accountId)
                ? accountId
                : Guid.Empty;
        }
    }

    private static bool TryReadGuidClaim(System.Security.Claims.ClaimsPrincipal principal, string claimType, out Guid value)
    {
        value = Guid.Empty;
        var raw = principal.FindFirst(claimType)?.Value;
        return Guid.TryParse(raw, out value) && value != Guid.Empty;
    }
}

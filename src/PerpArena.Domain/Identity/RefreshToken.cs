using PerpArena.Domain.Common;

namespace PerpArena.Domain.Identity;

public sealed class RefreshToken : Entity
{
    private RefreshToken()
    {
    }

    private RefreshToken(
        Guid id,
        Guid userId,
        string tokenHash,
        Guid familyId,
        DateTimeOffset expiresAt,
        DateTimeOffset createdAt)
        : base(id)
    {
        UserId = userId;
        TokenHash = tokenHash;
        FamilyId = familyId;
        ExpiresAt = expiresAt;
        CreatedAt = createdAt;
    }

    public Guid UserId { get; private set; }

    public string TokenHash { get; private set; } = string.Empty;

    public Guid FamilyId { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public Guid? ReplacedByTokenId { get; private set; }

    public bool IsRevoked => RevokedAt.HasValue;

    public bool IsExpired(DateTimeOffset utcNow) => utcNow >= ExpiresAt;

    public static Result<RefreshToken> Create(
        Guid userId,
        string tokenHash,
        Guid familyId,
        DateTimeOffset expiresAt,
        DateTimeOffset createdAt)
    {
        if (userId == Guid.Empty)
        {
            return Error.Validation("refresh_token.user_id_required", "User ID is required.");
        }

        if (string.IsNullOrWhiteSpace(tokenHash) || tokenHash.Length != 64)
        {
            return Error.Validation("refresh_token.invalid_hash", "Token hash must be a 64-character hex string.");
        }

        if (familyId == Guid.Empty)
        {
            return Error.Validation("refresh_token.family_id_required", "Token family ID is required.");
        }

        if (expiresAt <= createdAt)
        {
            return Error.Validation("refresh_token.invalid_expiry", "Expiry time must be after creation time.");
        }

        return Result.Success(new RefreshToken(
            Guid.CreateVersion7(),
            userId,
            tokenHash,
            familyId,
            expiresAt,
            createdAt));
    }

    public void Revoke(DateTimeOffset utcNow, Guid? replacedByTokenId = null)
    {
        if (IsRevoked)
        {
            return;
        }

        RevokedAt = utcNow;
        ReplacedByTokenId = replacedByTokenId;
    }
}

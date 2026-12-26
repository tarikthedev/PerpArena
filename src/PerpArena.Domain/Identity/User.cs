using PerpArena.Domain.Common;

namespace PerpArena.Domain.Identity;

public sealed class User : AggregateRoot
{
    private User()
    {
    }

    private User(
        Guid id,
        string email,
        string passwordHash,
        string securityStamp,
        DateTimeOffset utcNow)
        : base(id)
    {
        Email = email;
        PasswordHash = passwordHash;
        SecurityStamp = securityStamp;
        IsActive = true;
        CreatedAt = utcNow;
        UpdatedAt = utcNow;
    }

    public string Email { get; private set; } = string.Empty;

    public string PasswordHash { get; private set; } = string.Empty;

    public string SecurityStamp { get; private set; } = string.Empty;

    public int FailedLoginCount { get; private set; }

    public DateTimeOffset? LockoutEndAt { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<User> Create(string email, string passwordHash, DateTimeOffset utcNow) =>
        Create(Guid.CreateVersion7(), email, passwordHash, utcNow);

    public static Result<User> Create(Guid id, string email, string passwordHash, DateTimeOffset utcNow)
    {
        if (id == Guid.Empty)
        {
            return Error.Validation("user.id_required", "User ID cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(email))
        {
            return Error.Validation("user.email_required", "Email address is required.");
        }

        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            return Error.Validation("user.password_hash_required", "Password hash is required.");
        }

        var normalizedEmail = email.Trim().ToLowerInvariant();
        if (normalizedEmail.Length > 255)
        {
            return Error.Validation("user.email_too_long", "Email address must not exceed 255 characters.");
        }

        return Result.Success(new User(
            id,
            normalizedEmail,
            passwordHash,
            Guid.NewGuid().ToString("N"),
            utcNow));
    }

    public bool IsLockedOut(DateTimeOffset utcNow) =>
        LockoutEndAt.HasValue && LockoutEndAt.Value > utcNow;

    public void RecordFailedLogin(
        DateTimeOffset utcNow,
        int maxFailedAttempts = 5,
        TimeSpan? lockoutDuration = null)
    {
        if (LockoutEndAt.HasValue && LockoutEndAt.Value <= utcNow)
        {
            FailedLoginCount = 0;
            LockoutEndAt = null;
        }

        FailedLoginCount++;
        if (FailedLoginCount >= maxFailedAttempts)
        {
            LockoutEndAt = utcNow.Add(lockoutDuration ?? TimeSpan.FromMinutes(15));
        }

        UpdatedAt = utcNow;
    }

    public void RecordSuccessfulLogin(DateTimeOffset utcNow)
    {
        FailedLoginCount = 0;
        LockoutEndAt = null;
        UpdatedAt = utcNow;
    }

    public void RotateSecurityStamp(DateTimeOffset utcNow)
    {
        SecurityStamp = Guid.NewGuid().ToString("N");
        UpdatedAt = utcNow;
    }
}

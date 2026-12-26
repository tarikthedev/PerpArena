using Shouldly;
using PerpArena.Domain.Identity;
using Xunit;

namespace PerpArena.Domain.UnitTests.Identity;

public sealed class UserLockoutTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RecordFailedLogin_ShouldLockUserAfterFiveAttempts()
    {
        var user = User.Create("Trader@Example.com", "argon2-hash", Now).Value;
        user.Email.ShouldBe("trader@example.com");

        for (var i = 0; i < 4; i++)
        {
            user.RecordFailedLogin(Now.AddSeconds(i));
            user.IsLockedOut(Now.AddSeconds(i)).ShouldBeFalse();
        }

        user.RecordFailedLogin(Now.AddSeconds(4));
        user.FailedLoginCount.ShouldBe(5);
        user.IsLockedOut(Now.AddMinutes(1)).ShouldBeTrue();
        user.IsLockedOut(Now.AddMinutes(16)).ShouldBeFalse();
    }

    [Fact]
    public void RecordSuccessfulLogin_ShouldResetCounterAndLockout()
    {
        var user = User.Create("trader@example.com", "argon2-hash", Now).Value;
        for (var i = 0; i < 5; i++)
        {
            user.RecordFailedLogin(Now);
        }

        user.RecordSuccessfulLogin(Now.AddMinutes(20));

        user.FailedLoginCount.ShouldBe(0);
        user.LockoutEndAt.ShouldBeNull();
        user.IsLockedOut(Now.AddMinutes(20)).ShouldBeFalse();
    }

    [Fact]
    public void RefreshToken_Revoke_ShouldBeIdempotent()
    {
        var userId = Guid.CreateVersion7();
        var familyId = Guid.CreateVersion7();
        var replacementId = Guid.CreateVersion7();
        var token = RefreshToken.Create(userId, new string('a', 64), familyId, Now.AddDays(14), Now).Value;

        token.IsRevoked.ShouldBeFalse();
        token.Revoke(Now.AddMinutes(1), replacementId);
        token.IsRevoked.ShouldBeTrue();
        token.RevokedAt.ShouldBe(Now.AddMinutes(1));
        token.ReplacedByTokenId.ShouldBe(replacementId);

        token.Revoke(Now.AddMinutes(5), Guid.CreateVersion7());
        token.RevokedAt.ShouldBe(Now.AddMinutes(1));
        token.ReplacedByTokenId.ShouldBe(replacementId);
    }
}

using Shouldly;
using PerpArena.Application.Modules.Auth;
using Xunit;

namespace PerpArena.Application.UnitTests.Auth;

public sealed class AuthValidatorTests
{
    private readonly RegisterRequestValidator _validator = new();

    [Fact]
    public void RegisterValidator_ShouldAcceptValidStrongCredentials()
    {
        var result = _validator.Validate(new RegisterRequest("trader@perparena.test", "StrongPass1"));
        result.IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("", "StrongPass1")]
    [InlineData("not-an-email", "StrongPass1")]
    [InlineData("trader@perparena.test", "short1A")]
    [InlineData("trader@perparena.test", "nouppercase1")]
    [InlineData("trader@perparena.test", "NOLOWERCASE1")]
    [InlineData("trader@perparena.test", "NoDigitsHere")]
    public void RegisterValidator_ShouldRejectInvalidCredentials(string email, string password)
    {
        var result = _validator.Validate(new RegisterRequest(email, password));
        result.IsValid.ShouldBeFalse();
    }
}

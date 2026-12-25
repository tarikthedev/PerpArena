using Shouldly;
using TradeCore.Application.Modules.Auth;
using Xunit;

namespace TradeCore.Application.UnitTests.Auth;

public sealed class AuthValidatorTests
{
    private readonly RegisterRequestValidator _validator = new();

    [Fact]
    public void RegisterValidator_ShouldAcceptValidStrongCredentials()
    {
        var result = _validator.Validate(new RegisterRequest("trader@tradecore.test", "StrongPass1"));
        result.IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("", "StrongPass1")]
    [InlineData("not-an-email", "StrongPass1")]
    [InlineData("trader@tradecore.test", "short1A")]
    [InlineData("trader@tradecore.test", "nouppercase1")]
    [InlineData("trader@tradecore.test", "NOLOWERCASE1")]
    [InlineData("trader@tradecore.test", "NoDigitsHere")]
    public void RegisterValidator_ShouldRejectInvalidCredentials(string email, string password)
    {
        var result = _validator.Validate(new RegisterRequest(email, password));
        result.IsValid.ShouldBeFalse();
    }
}

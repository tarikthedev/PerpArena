using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace TradeCore.Application.UnitTests;

public sealed class DependencyInjectionTests
{
    [Fact]
    public void AddApplication_ShouldBuildServiceProviderCleanly()
    {
        var services = new ServiceCollection();

        services.AddApplication();

        using var provider = services.BuildServiceProvider(validateScopes: true);
        provider.ShouldNotBeNull();
    }
}

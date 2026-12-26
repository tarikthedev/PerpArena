using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using PerpArena.Application.Modules.Accounts;
using PerpArena.Application.Modules.Analytics;
using PerpArena.Application.Modules.Auth;
using PerpArena.Application.Modules.MarketData;
using PerpArena.Application.Modules.Matching;
using PerpArena.Application.Modules.Orders;
using PerpArena.Application.Modules.Portfolio;
using PerpArena.Application.Modules.Social;
using PerpArena.Domain.Services;

namespace PerpArena.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, includeInternalTypes: true);
        services.AddSingleton<IFeeCalculator, PercentageFeeCalculator>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IInstrumentService, InstrumentService>();
        services.AddScoped<IOrderService, OrderService>();
        services.AddScoped<IOrderMatchingEngine, OrderMatchingEngine>();
        services.AddScoped<IPortfolioService, PortfolioService>();
        services.AddScoped<ISocialService, SocialService>();
        services.AddScoped<IAnalyticsService, AnalyticsService>();
        return services;
    }
}

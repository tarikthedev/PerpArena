using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using TradeCore.Application.Modules.Accounts;
using TradeCore.Application.Modules.Analytics;
using TradeCore.Application.Modules.Auth;
using TradeCore.Application.Modules.MarketData;
using TradeCore.Application.Modules.Matching;
using TradeCore.Application.Modules.Orders;
using TradeCore.Application.Modules.Portfolio;
using TradeCore.Application.Modules.Social;
using TradeCore.Domain.Services;

namespace TradeCore.Application;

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

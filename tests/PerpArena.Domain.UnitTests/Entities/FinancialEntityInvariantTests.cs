using Shouldly;
using PerpArena.Domain.Accounts;
using PerpArena.Domain.Common;
using PerpArena.Domain.MarketData;
using PerpArena.Domain.Orders;
using PerpArena.Domain.Portfolio;
using Xunit;

namespace PerpArena.Domain.UnitTests.Entities;

public sealed class FinancialEntityInvariantTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TradingAccount_ThreeBuckets_ShouldMaintainWalletBalance()
    {
        var userId = Guid.CreateVersion7();
        var accountResult = TradingAccount.Create(userId, "usd", 1_000m, Now);

        accountResult.IsSuccess.ShouldBeTrue();
        var account = accountResult.Value;
        account.Currency.ShouldBe("USD");
        account.AvailableBalance.ShouldBe(1_000m);
        account.ReservedBalance.ShouldBe(0m);
        account.PositionMargin.ShouldBe(0m);
        account.TotalBalance.ShouldBe(1_000m);
        account.DefaultLeverage.ShouldBe(5);

        account.ReserveFunds(300m, Now.AddSeconds(1)).IsSuccess.ShouldBeTrue();
        account.AvailableBalance.ShouldBe(700m);
        account.ReservedBalance.ShouldBe(300m);
        account.TotalBalance.ShouldBe(1_000m);

        account.ReleaseFunds(300m, Now.AddSeconds(2)).IsSuccess.ShouldBeTrue();
        account.LockPositionMargin(200m, Now.AddSeconds(3)).IsSuccess.ShouldBeTrue();
        account.AvailableBalance.ShouldBe(800m);
        account.PositionMargin.ShouldBe(200m);
        account.TotalBalance.ShouldBe(1_000m);

        account.ReleasePositionMargin(200m, Now.AddSeconds(4)).IsSuccess.ShouldBeTrue();
        account.AvailableBalance.ShouldBe(1_000m);
        account.PositionMargin.ShouldBe(0m);
    }

    [Fact]
    public void TradingAccount_RealizedPnl_ShouldClampAtZeroWithInsuranceAbsorption()
    {
        var account = TradingAccount.Create(Guid.CreateVersion7(), "USD", 100m, Now).Value;

        var win = account.ApplyRealizedPnl(50m, Now);
        win.IsSuccess.ShouldBeTrue();
        win.Value.ShouldBe(0m);
        account.AvailableBalance.ShouldBe(150m);

        var gapLoss = account.ApplyRealizedPnl(-210m, Now.AddSeconds(1));
        gapLoss.IsSuccess.ShouldBeTrue();
        gapLoss.Value.ShouldBe(60m);
        account.AvailableBalance.ShouldBe(0m);
    }

    [Fact]
    public void TradingAccount_ShouldRejectNegativeInitialBalanceAndOverdrafts()
    {
        var userId = Guid.CreateVersion7();

        TradingAccount.Create(userId, "USD", -1m, Now).IsFailure.ShouldBeTrue();
        TradingAccount.Create(userId, "US", 100m, Now).IsFailure.ShouldBeTrue();
        TradingAccount.Create(userId, "USD", 100m, Now, defaultLeverage: 25).IsFailure.ShouldBeTrue();

        var account = TradingAccount.Create(userId, "USD", 500m, Now).Value;

        account.ReserveFunds(0m, Now).IsFailure.ShouldBeTrue();
        account.ReserveFunds(500.01m, Now).Error.Type.ShouldBe(ErrorType.BusinessRule);
        account.LockPositionMargin(500.01m, Now).Error.Type.ShouldBe(ErrorType.BusinessRule);
        account.ReleasePositionMargin(1m, Now).Error.Type.ShouldBe(ErrorType.BusinessRule);
    }

    [Fact]
    public void Order_Create_ShouldEnforceFuturesRulesAndInitialStatus()
    {
        var accountId = Guid.CreateVersion7();
        var instrumentId = Guid.CreateVersion7();

        Order.Create(accountId, instrumentId, OrderSide.Buy, OrderType.Limit, 1m, null, null, null, 100m, "key-1", Now)
            .IsFailure.ShouldBeTrue();
        Order.Create(accountId, instrumentId, OrderSide.Sell, OrderType.StopLoss, 1m, null, null, null, 0m, "key-2", Now)
            .IsFailure.ShouldBeTrue();
        Order.Create(accountId, instrumentId, OrderSide.Buy, OrderType.Market, 1m, null, null, 100m, 100m, "key-3", Now, leverage: 25)
            .IsFailure.ShouldBeTrue();
        Order.Create(accountId, instrumentId, OrderSide.Sell, OrderType.Market, 1m, null, null, null, 10m, "key-4", Now, reduceOnly: true)
            .IsFailure.ShouldBeTrue();

        var limitOrder = Order.Create(accountId, instrumentId, OrderSide.Buy, OrderType.Limit, 2m, 150m, null, 150m, 60m, "key-5", Now, leverage: 5);
        limitOrder.IsSuccess.ShouldBeTrue();
        limitOrder.Value.Status.ShouldBe(OrderStatus.Open);
        limitOrder.Value.Leverage.ShouldBe(5);
        limitOrder.Value.RemainingReservedAmount.ShouldBe(60m);

        var stopOrder = Order.Create(accountId, instrumentId, OrderSide.Sell, OrderType.StopLoss, 5m, null, 95m, null, 0m, "key-6", Now, leverage: 10, reduceOnly: true);
        stopOrder.IsSuccess.ShouldBeTrue();
        stopOrder.Value.Status.ShouldBe(OrderStatus.PendingTrigger);
        stopOrder.Value.ReduceOnly.ShouldBeTrue();
    }

    [Fact]
    public void Instrument_Create_ShouldValidateFuturesSpecs()
    {
        Instrument.Create("btcusdt", "btcusdt", "Bitcoin Perpetual", AssetType.Perpetual, "usd", 0.1m, 0.001m, 0.001m, 1000m, 0m, Now, maxLeverage: 20, maintenanceMarginRate: 0.005m)
            .IsSuccess.ShouldBeTrue();

        Instrument.Create("BTCUSDT", "BTCUSDT", "Bitcoin Perpetual", AssetType.Perpetual, "USD", 0.1m, 0.001m, 0.001m, 1000m, 0m, Now, maxLeverage: 0)
            .IsFailure.ShouldBeTrue();

        Instrument.Create("BTCUSDT", "BTCUSDT", "Bitcoin Perpetual", AssetType.Perpetual, "USD", 0.1m, 0.001m, 0.001m, 1000m, 0m, Now, maintenanceMarginRate: 0m)
            .IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void Trade_Create_ShouldSupportLiquidationFlag()
    {
        var id = Guid.CreateVersion7();

        Trade.Create(id, id, id, OrderSide.Buy, 0m, 1m, 0m, 0m, 0m, Now).IsFailure.ShouldBeTrue();
        var valid = Trade.Create(id, id, id, OrderSide.Sell, 100m, 2m, 200m, 0m, -20m, Now, isLiquidation: true);
        valid.IsSuccess.ShouldBeTrue();
        valid.Value.IsLiquidation.ShouldBeTrue();
    }
}

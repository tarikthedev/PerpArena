using PerpArena.Domain.Accounts;
using PerpArena.Domain.Common;
using PerpArena.Domain.Orders;

namespace PerpArena.Domain.Portfolio;

public sealed record PositionFillOutcome(
    decimal ClosedQuantity,
    decimal OpenedQuantity,
    decimal ReleasedPositionMargin,
    decimal AddedPositionMargin,
    decimal RawRealizedPnl,
    decimal NetRealizedPnl,
    bool DidFlip);

/// <summary>
/// One-way USD-M Perpetual Futures position.
/// Positive NetQuantity = Long, Negative NetQuantity = Short, Zero = Flat.
/// </summary>
public sealed class Position : AggregateRoot
{
    private Position()
    {
    }

    private Position(
        Guid id,
        Guid accountId,
        Guid instrumentId,
        int leverage,
        DateTimeOffset utcNow)
        : base(id)
    {
        AccountId = accountId;
        InstrumentId = instrumentId;
        NetQuantity = 0m;
        Leverage = leverage;
        InitialMargin = 0m;
        AverageEntryPrice = 0m;
        CumulativeRealizedPnl = 0m;
        CreatedAt = utcNow;
        UpdatedAt = utcNow;
    }

    public Guid AccountId { get; private set; }

    public Guid InstrumentId { get; private set; }

    /// <summary>
    /// Signed base quantity: &gt; 0 is Long, &lt; 0 is Short, 0 is Flat.
    /// </summary>
    public decimal NetQuantity { get; private set; }

    public int Leverage { get; private set; } = 5;

    public decimal InitialMargin { get; private set; }

    public decimal AverageEntryPrice { get; private set; }

    public decimal CumulativeRealizedPnl { get; private set; }

    public decimal AbsoluteQuantity => Math.Abs(NetQuantity);

    public bool IsOpen => NetQuantity != 0m;

    public string PositionSide => NetQuantity > 0m ? "Long" : NetQuantity < 0m ? "Short" : "Flat";

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<Position> Create(
        Guid accountId,
        Guid instrumentId,
        DateTimeOffset utcNow,
        int leverage = 5)
    {
        if (accountId == Guid.Empty)
        {
            return Error.Validation("position.account_id_required", "Account ID is required.");
        }

        if (instrumentId == Guid.Empty)
        {
            return Error.Validation("position.instrument_id_required", "Instrument ID is required.");
        }

        if (leverage is < TradingAccount.MinLeverage or > TradingAccount.MaxLeverage)
        {
            return Error.Validation("position.invalid_leverage", $"Leverage must be between {TradingAccount.MinLeverage} and {TradingAccount.MaxLeverage}.");
        }

        return Result.Success(new Position(
            Guid.CreateVersion7(),
            accountId,
            instrumentId,
            leverage,
            utcNow));
    }

    public Result<PositionFillOutcome> ApplyFuturesFill(
        OrderSide side,
        decimal fillQuantity,
        decimal executionPrice,
        int orderLeverage,
        decimal feeAmount,
        DateTimeOffset utcNow)
    {
        if (fillQuantity <= 0m)
        {
            return Error.Validation("position.invalid_quantity", "Fill quantity must be greater than zero.");
        }

        if (executionPrice <= 0m)
        {
            return Error.Validation("position.invalid_price", "Execution price must be greater than zero.");
        }

        if (orderLeverage is < TradingAccount.MinLeverage or > TradingAccount.MaxLeverage)
        {
            return Error.Validation("position.invalid_leverage", $"Leverage must be between {TradingAccount.MinLeverage} and {TradingAccount.MaxLeverage}.");
        }

        if (feeAmount < 0m)
        {
            return Error.Validation("position.invalid_fee", "Fee amount cannot be negative.");
        }

        var signedFill = side == OrderSide.Buy ? fillQuantity : -fillQuantity;
        var isFlat = NetQuantity == 0m;
        var isSameDirection = !isFlat && ((NetQuantity > 0m && signedFill > 0m) || (NetQuantity < 0m && signedFill < 0m));

        checked
        {
            // Case 1: Opening a new position or increasing an existing same-direction position.
            if (isFlat || isSameDirection)
            {
                var addedMargin = MoneyMath.CeilingToScale((fillQuantity * executionPrice) / orderLeverage);
                var existingAbs = AbsoluteQuantity;
                var newAbs = existingAbs + fillQuantity;

                AverageEntryPrice = isFlat
                    ? executionPrice
                    : MoneyMath.RoundHalfEven(((existingAbs * AverageEntryPrice) + (fillQuantity * executionPrice)) / newAbs);

                NetQuantity += signedFill;
                InitialMargin += addedMargin;
                Leverage = orderLeverage;
                CumulativeRealizedPnl -= feeAmount;
                UpdatedAt = utcNow;

                return Result.Success(new PositionFillOutcome(
                    ClosedQuantity: 0m,
                    OpenedQuantity: fillQuantity,
                    ReleasedPositionMargin: 0m,
                    AddedPositionMargin: addedMargin,
                    RawRealizedPnl: 0m,
                    NetRealizedPnl: -feeAmount,
                    DidFlip: false));
            }

            var currentAbs = AbsoluteQuantity;

            // Case 2: Partial or full close of the opposite-side position.
            if (fillQuantity <= currentAbs)
            {
                var rawPnl = MoneyMath.RoundHalfEven(
                    (NetQuantity > 0m ? executionPrice - AverageEntryPrice : AverageEntryPrice - executionPrice) * fillQuantity);
                var netPnl = rawPnl - feeAmount;
                var releasedMargin = fillQuantity == currentAbs
                    ? InitialMargin
                    : MoneyMath.FloorToScale(InitialMargin * (fillQuantity / currentAbs));

                InitialMargin -= releasedMargin;
                NetQuantity += signedFill;
                CumulativeRealizedPnl += netPnl;

                if (NetQuantity == 0m)
                {
                    AverageEntryPrice = 0m;
                    InitialMargin = 0m;
                }

                UpdatedAt = utcNow;

                return Result.Success(new PositionFillOutcome(
                    ClosedQuantity: fillQuantity,
                    OpenedQuantity: 0m,
                    ReleasedPositionMargin: releasedMargin,
                    AddedPositionMargin: 0m,
                    RawRealizedPnl: rawPnl,
                    NetRealizedPnl: netPnl,
                    DidFlip: false));
            }

            // Case 3: Flip — close entire existing position and open the excess quantity on the opposite side.
            var closeQty = currentAbs;
            var openQty = fillQuantity - closeQty;
            var flipRawPnl = MoneyMath.RoundHalfEven(
                (NetQuantity > 0m ? executionPrice - AverageEntryPrice : AverageEntryPrice - executionPrice) * closeQty);
            var flipNetPnl = flipRawPnl - feeAmount;
            var fullReleasedMargin = InitialMargin;
            var newAddedMargin = MoneyMath.CeilingToScale((openQty * executionPrice) / orderLeverage);

            NetQuantity = side == OrderSide.Buy ? openQty : -openQty;
            AverageEntryPrice = executionPrice;
            Leverage = orderLeverage;
            InitialMargin = newAddedMargin;
            CumulativeRealizedPnl += flipNetPnl;
            UpdatedAt = utcNow;

            return Result.Success(new PositionFillOutcome(
                ClosedQuantity: closeQty,
                OpenedQuantity: openQty,
                ReleasedPositionMargin: fullReleasedMargin,
                AddedPositionMargin: newAddedMargin,
                RawRealizedPnl: flipRawPnl,
                NetRealizedPnl: flipNetPnl,
                DidFlip: true));
        }
    }

    public decimal CalculateUnrealizedPnl(decimal markPrice)
    {
        if (NetQuantity == 0m || markPrice <= 0m)
        {
            return 0m;
        }

        return MoneyMath.RoundHalfEven(checked((markPrice - AverageEntryPrice) * NetQuantity));
    }
}

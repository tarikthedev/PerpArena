using TradeCore.Domain.Common;
using TradeCore.Domain.Orders;

namespace TradeCore.Domain.Portfolio;

/// <summary>
/// Immutable execution record produced for each partial or full fill of an order.
/// </summary>
public sealed class Trade : Entity
{
    private Trade()
    {
    }

    private Trade(
        Guid id,
        Guid orderId,
        Guid accountId,
        Guid instrumentId,
        OrderSide side,
        decimal executionPrice,
        decimal quantity,
        decimal grossAmount,
        decimal feeAmount,
        decimal realizedPnl,
        bool isLiquidation,
        DateTimeOffset executedAt)
        : base(id)
    {
        OrderId = orderId;
        AccountId = accountId;
        InstrumentId = instrumentId;
        Side = side;
        ExecutionPrice = executionPrice;
        Quantity = quantity;
        GrossAmount = grossAmount;
        FeeAmount = feeAmount;
        RealizedPnl = realizedPnl;
        IsLiquidation = isLiquidation;
        ExecutedAt = executedAt;
    }

    public long SequenceNumber { get; private set; }

    public Guid OrderId { get; private set; }

    public Guid AccountId { get; private set; }

    public Guid InstrumentId { get; private set; }

    public OrderSide Side { get; private set; }

    public decimal ExecutionPrice { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal GrossAmount { get; private set; }

    public decimal FeeAmount { get; private set; }

    public decimal RealizedPnl { get; private set; }

    public bool IsLiquidation { get; private set; }

    public DateTimeOffset ExecutedAt { get; private set; }

    public static Result<Trade> Create(
        Guid orderId,
        Guid accountId,
        Guid instrumentId,
        OrderSide side,
        decimal executionPrice,
        decimal quantity,
        decimal grossAmount,
        decimal feeAmount,
        decimal realizedPnl,
        DateTimeOffset executedAt,
        bool isLiquidation = false)
    {
        if (orderId == Guid.Empty)
        {
            return Error.Validation("trade.order_id_required", "Order ID is required.");
        }

        if (accountId == Guid.Empty)
        {
            return Error.Validation("trade.account_id_required", "Account ID is required.");
        }

        if (instrumentId == Guid.Empty)
        {
            return Error.Validation("trade.instrument_id_required", "Instrument ID is required.");
        }

        if (executionPrice <= 0m)
        {
            return Error.Validation("trade.invalid_execution_price", "Execution price must be greater than zero.");
        }

        if (quantity <= 0m)
        {
            return Error.Validation("trade.invalid_quantity", "Trade quantity must be greater than zero.");
        }

        if (grossAmount < 0m)
        {
            return Error.Validation("trade.negative_gross_amount", "Gross amount cannot be negative.");
        }

        if (feeAmount < 0m)
        {
            return Error.Validation("trade.negative_fee_amount", "Fee amount cannot be negative.");
        }

        return Result.Success(new Trade(
            Guid.CreateVersion7(),
            orderId,
            accountId,
            instrumentId,
            side,
            executionPrice,
            quantity,
            grossAmount,
            feeAmount,
            realizedPnl,
            isLiquidation,
            executedAt));
    }
}

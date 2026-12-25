namespace TradeCore.Domain.Orders;

public enum OrderStatus : short
{
    PendingTrigger = 1,
    Open = 2,
    PartiallyFilled = 3,
    Filled = 4,
    Cancelled = 5,
    Rejected = 6
}

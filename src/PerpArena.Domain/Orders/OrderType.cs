namespace PerpArena.Domain.Orders;

public enum OrderType : short
{
    Market = 1,
    Limit = 2,
    StopLoss = 3,
    TakeProfit = 4
}

namespace TradeCore.Domain.Accounts;

public enum LedgerEntryType : short
{
    InitialDeposit = 1,
    OrderReserve = 2,
    OrderCancelRelease = 3,
    OrderRejectRelease = 4,
    OrderMarginRelease = 5,
    PositionMarginLock = 6,
    PositionMarginRelease = 7,
    RealizedPnlCredit = 8,
    RealizedPnlDebit = 9,
    FeeCharge = 10,
    LiquidationInsuranceAbsorption = 11,
    Adjustment = 12
}

namespace TradeCore.Domain.Accounts;

public enum LedgerReferenceType : short
{
    AccountProvisioning = 1,
    Order = 2,
    Trade = 3,
    System = 4,
    Liquidation = 5
}

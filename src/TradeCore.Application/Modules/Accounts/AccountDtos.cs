namespace TradeCore.Application.Modules.Accounts;

public sealed record AccountSummaryResponse(
    Guid AccountId,
    string Currency,
    decimal AvailableBalance,
    decimal ReservedBalance,
    decimal PositionMargin,
    decimal TotalBalance,
    int DefaultLeverage,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record LedgerEntryDto(
    Guid Id,
    long SequenceNumber,
    string EntryType,
    decimal AvailableDelta,
    decimal ReservedDelta,
    decimal PositionMarginDelta,
    decimal AvailableBalanceAfter,
    decimal ReservedBalanceAfter,
    decimal PositionMarginAfter,
    string ReferenceType,
    Guid ReferenceId,
    string? Description,
    DateTimeOffset CreatedAt);

public sealed record LedgerPageResponse(
    IReadOnlyList<LedgerEntryDto> Items,
    long? NextBeforeSequence,
    bool HasMore);

public sealed record AccountReconciliationReport(
    Guid AccountId,
    decimal AccountAvailable,
    decimal LedgerAvailableSum,
    decimal AccountReserved,
    decimal LedgerReservedSum,
    decimal AccountPositionMargin,
    decimal LedgerPositionMarginSum,
    bool IsBalanced);

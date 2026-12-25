using TradeCore.Domain.Common;

namespace TradeCore.Domain.Accounts;

/// <summary>
/// Immutable append-only financial ledger entry covering Available, Order Reserve, and Position Margin buckets.
/// Never update or delete persisted rows.
/// </summary>
public sealed class LedgerEntry : Entity
{
    private LedgerEntry()
    {
    }

    private LedgerEntry(
        Guid id,
        Guid accountId,
        LedgerEntryType entryType,
        decimal availableDelta,
        decimal reservedDelta,
        decimal positionMarginDelta,
        decimal availableBalanceAfter,
        decimal reservedBalanceAfter,
        decimal positionMarginAfter,
        LedgerReferenceType referenceType,
        Guid referenceId,
        string? description,
        DateTimeOffset createdAt)
        : base(id)
    {
        AccountId = accountId;
        EntryType = entryType;
        AvailableDelta = availableDelta;
        ReservedDelta = reservedDelta;
        PositionMarginDelta = positionMarginDelta;
        AvailableBalanceAfter = availableBalanceAfter;
        ReservedBalanceAfter = reservedBalanceAfter;
        PositionMarginAfter = positionMarginAfter;
        ReferenceType = referenceType;
        ReferenceId = referenceId;
        Description = description;
        CreatedAt = createdAt;
    }

    public long SequenceNumber { get; private set; }

    public Guid AccountId { get; private set; }

    public LedgerEntryType EntryType { get; private set; }

    public decimal AvailableDelta { get; private set; }

    public decimal ReservedDelta { get; private set; }

    public decimal PositionMarginDelta { get; private set; }

    public decimal AvailableBalanceAfter { get; private set; }

    public decimal ReservedBalanceAfter { get; private set; }

    public decimal PositionMarginAfter { get; private set; }

    public LedgerReferenceType ReferenceType { get; private set; }

    public Guid ReferenceId { get; private set; }

    public string? Description { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static Result<LedgerEntry> Create(
        Guid accountId,
        LedgerEntryType entryType,
        decimal availableDelta,
        decimal reservedDelta,
        decimal positionMarginDelta,
        decimal availableBalanceAfter,
        decimal reservedBalanceAfter,
        decimal positionMarginAfter,
        LedgerReferenceType referenceType,
        Guid referenceId,
        DateTimeOffset createdAt,
        string? description = null)
    {
        if (accountId == Guid.Empty)
        {
            return Error.Validation("ledger.account_id_required", "Account ID is required.");
        }

        if (referenceId == Guid.Empty)
        {
            return Error.Validation("ledger.reference_id_required", "Reference ID is required.");
        }

        if (availableBalanceAfter < 0m || reservedBalanceAfter < 0m || positionMarginAfter < 0m)
        {
            return Error.Validation("ledger.negative_balance_after", "Post-entry balances cannot be negative.");
        }

        if (description is { Length: > 500 })
        {
            return Error.Validation("ledger.description_too_long", "Description must not exceed 500 characters.");
        }

        return Result.Success(new LedgerEntry(
            Guid.CreateVersion7(),
            accountId,
            entryType,
            availableDelta,
            reservedDelta,
            positionMarginDelta,
            availableBalanceAfter,
            reservedBalanceAfter,
            positionMarginAfter,
            referenceType,
            referenceId,
            description?.Trim(),
            createdAt));
    }
}

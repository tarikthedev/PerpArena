using TradeCore.Application.Abstractions;
using TradeCore.Domain.Accounts;
using TradeCore.Domain.Common;

namespace TradeCore.Application.Modules.Accounts;

public sealed class AccountService : IAccountService
{
    private const int MinPageSize = 1;
    private const int MaxPageSize = 100;

    private readonly IAccountRepository _accountRepository;
    private readonly IRowLocker _rowLocker;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public AccountService(
        IAccountRepository accountRepository,
        IRowLocker rowLocker,
        ITransactionRunner transactionRunner,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IClock clock)
    {
        _accountRepository = accountRepository;
        _rowLocker = rowLocker;
        _transactionRunner = transactionRunner;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result<AccountSummaryResponse>> GetMyAccountAsync(CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        var account = await _accountRepository.GetByIdReadOnlyAsync(_currentUser.AccountId, cancellationToken);
        if (account is null)
        {
            return Error.NotFound("account.not_found", "Trading account was not found.");
        }

        return Result.Success(ToSummary(account));
    }

    public async Task<Result<LedgerPageResponse>> GetMyLedgerHistoryAsync(
        long? beforeSequence,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return Error.Unauthorized("auth.unauthenticated", "Authentication is required.");
        }

        if (pageSize is < MinPageSize or > MaxPageSize)
        {
            return Error.Validation(
                "ledger.invalid_page_size",
                $"Page size must be between {MinPageSize} and {MaxPageSize}.");
        }

        if (beforeSequence is <= 0)
        {
            return Error.Validation("ledger.invalid_cursor", "Cursor sequence number must be greater than zero.");
        }

        var rows = await _accountRepository.GetLedgerEntriesPageAsync(
            _currentUser.AccountId,
            beforeSequence,
            pageSize + 1,
            cancellationToken);

        var hasMore = rows.Count > pageSize;
        var pageRows = hasMore ? rows.Take(pageSize).ToList() : rows.ToList();

        var items = pageRows
            .Select(e => new LedgerEntryDto(
                e.Id,
                e.SequenceNumber,
                e.EntryType.ToString(),
                e.AvailableDelta,
                e.ReservedDelta,
                e.PositionMarginDelta,
                e.AvailableBalanceAfter,
                e.ReservedBalanceAfter,
                e.PositionMarginAfter,
                e.ReferenceType.ToString(),
                e.ReferenceId,
                e.Description,
                e.CreatedAt))
            .ToList();

        long? nextCursor = hasMore && items.Count > 0 ? items[^1].SequenceNumber : null;
        return Result.Success(new LedgerPageResponse(items, nextCursor, hasMore));
    }

    public async Task<Result<AccountSummaryResponse>> ReserveFundsAtomicallyAsync(
        Guid accountId,
        decimal amount,
        LedgerReferenceType referenceType,
        Guid referenceId,
        string? description = null,
        CancellationToken cancellationToken = default)
    {
        return await _transactionRunner.ExecuteInTransactionAsync<Result<AccountSummaryResponse>>(async ct =>
        {
            var account = await _rowLocker.LockAccountAsync(accountId, ct);
            if (account is null)
            {
                return Error.NotFound("account.not_found", "Trading account was not found.");
            }

            var now = _clock.UtcNow;
            var reserveResult = account.ReserveFunds(amount, now);
            if (reserveResult.IsFailure)
            {
                return reserveResult.Error;
            }

            var ledgerResult = LedgerEntry.Create(
                account.Id,
                LedgerEntryType.OrderReserve,
                availableDelta: -amount,
                reservedDelta: amount,
                positionMarginDelta: 0m,
                availableBalanceAfter: account.AvailableBalance,
                reservedBalanceAfter: account.ReservedBalance,
                positionMarginAfter: account.PositionMargin,
                referenceType,
                referenceId,
                now,
                description);
            if (ledgerResult.IsFailure)
            {
                return ledgerResult.Error;
            }

            _accountRepository.AddLedgerEntry(ledgerResult.Value);
            await _unitOfWork.SaveChangesAsync(ct);

            return Result.Success(ToSummary(account));
        }, cancellationToken);
    }

    public async Task<Result<AccountSummaryResponse>> ReleaseFundsAtomicallyAsync(
        Guid accountId,
        decimal amount,
        LedgerEntryType releaseEntryType,
        LedgerReferenceType referenceType,
        Guid referenceId,
        string? description = null,
        CancellationToken cancellationToken = default)
    {
        return await _transactionRunner.ExecuteInTransactionAsync<Result<AccountSummaryResponse>>(async ct =>
        {
            var account = await _rowLocker.LockAccountAsync(accountId, ct);
            if (account is null)
            {
                return Error.NotFound("account.not_found", "Trading account was not found.");
            }

            var now = _clock.UtcNow;
            var releaseResult = account.ReleaseFunds(amount, now);
            if (releaseResult.IsFailure)
            {
                return releaseResult.Error;
            }

            var ledgerResult = LedgerEntry.Create(
                account.Id,
                releaseEntryType,
                availableDelta: amount,
                reservedDelta: -amount,
                positionMarginDelta: 0m,
                availableBalanceAfter: account.AvailableBalance,
                reservedBalanceAfter: account.ReservedBalance,
                positionMarginAfter: account.PositionMargin,
                referenceType,
                referenceId,
                now,
                description);
            if (ledgerResult.IsFailure)
            {
                return ledgerResult.Error;
            }

            _accountRepository.AddLedgerEntry(ledgerResult.Value);
            await _unitOfWork.SaveChangesAsync(ct);

            return Result.Success(ToSummary(account));
        }, cancellationToken);
    }

    private static AccountSummaryResponse ToSummary(TradingAccount account) =>
        new(
            account.Id,
            account.Currency,
            account.AvailableBalance,
            account.ReservedBalance,
            account.PositionMargin,
            account.TotalBalance,
            account.DefaultLeverage,
            account.CreatedAt,
            account.UpdatedAt);
}

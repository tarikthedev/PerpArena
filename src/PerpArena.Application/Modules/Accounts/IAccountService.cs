using PerpArena.Domain.Accounts;
using PerpArena.Domain.Common;

namespace PerpArena.Application.Modules.Accounts;

public interface IAccountService
{
    Task<Result<AccountSummaryResponse>> GetMyAccountAsync(CancellationToken cancellationToken = default);

    Task<Result<LedgerPageResponse>> GetMyLedgerHistoryAsync(
        long? beforeSequence,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<Result<AccountSummaryResponse>> ReserveFundsAtomicallyAsync(
        Guid accountId,
        decimal amount,
        LedgerReferenceType referenceType,
        Guid referenceId,
        string? description = null,
        CancellationToken cancellationToken = default);

    Task<Result<AccountSummaryResponse>> ReleaseFundsAtomicallyAsync(
        Guid accountId,
        decimal amount,
        LedgerEntryType releaseEntryType,
        LedgerReferenceType referenceType,
        Guid referenceId,
        string? description = null,
        CancellationToken cancellationToken = default);
}

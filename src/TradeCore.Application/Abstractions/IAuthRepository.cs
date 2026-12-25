using TradeCore.Domain.Accounts;
using TradeCore.Domain.Identity;

namespace TradeCore.Application.Abstractions;

public interface IAuthRepository
{
    Task<bool> EmailExistsAsync(string normalizedEmail, CancellationToken cancellationToken = default);

    Task<User?> GetUserByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);

    Task<User?> GetUserByIdAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<TradingAccount?> GetAccountByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<RefreshToken?> GetRefreshTokenByHashAsync(string tokenHash, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RefreshToken>> GetActiveTokensByFamilyAsync(Guid familyId, CancellationToken cancellationToken = default);

    void AddUser(User user);

    void AddTradingAccount(TradingAccount account);

    void AddLedgerEntry(LedgerEntry entry);

    void AddRefreshToken(RefreshToken token);

    Task<bool> SaveChangesHandlingUniqueViolationAsync(CancellationToken cancellationToken = default);
}

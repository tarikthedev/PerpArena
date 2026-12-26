using Microsoft.EntityFrameworkCore;
using Npgsql;
using PerpArena.Application.Abstractions;
using PerpArena.Domain.Accounts;
using PerpArena.Domain.Identity;

namespace PerpArena.Infrastructure.Persistence.Repositories;

public sealed class AuthRepository : IAuthRepository
{
    private readonly PerpArenaDbContext _dbContext;

    public AuthRepository(PerpArenaDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<bool> EmailExistsAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        _dbContext.Users.AnyAsync(u => u.Email == normalizedEmail, cancellationToken);

    public Task<User?> GetUserByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        _dbContext.Users.SingleOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);

    public Task<User?> GetUserByIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        _dbContext.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);

    public Task<TradingAccount?> GetAccountByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        _dbContext.TradingAccounts.SingleOrDefaultAsync(a => a.UserId == userId, cancellationToken);

    public Task<RefreshToken?> GetRefreshTokenByHashAsync(string tokenHash, CancellationToken cancellationToken = default) =>
        _dbContext.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

    public async Task<IReadOnlyList<RefreshToken>> GetActiveTokensByFamilyAsync(
        Guid familyId,
        CancellationToken cancellationToken = default) =>
        await _dbContext.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ToListAsync(cancellationToken);

    public void AddUser(User user) => _dbContext.Users.Add(user);

    public void AddTradingAccount(TradingAccount account) => _dbContext.TradingAccounts.Add(account);

    public void AddLedgerEntry(LedgerEntry entry) => _dbContext.LedgerEntries.Add(entry);

    public void AddRefreshToken(RefreshToken token) => _dbContext.RefreshTokens.Add(token);

    public async Task<bool> SaveChangesHandlingUniqueViolationAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
    }
}

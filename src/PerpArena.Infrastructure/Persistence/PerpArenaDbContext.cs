using Microsoft.EntityFrameworkCore;
using PerpArena.Application.Abstractions;
using PerpArena.Domain.Accounts;
using PerpArena.Domain.Identity;
using PerpArena.Domain.MarketData;
using PerpArena.Domain.Orders;
using PerpArena.Domain.Portfolio;
using PerpArena.Domain.Social;
using PerpArena.Infrastructure.Persistence.Entities;

namespace PerpArena.Infrastructure.Persistence;

public sealed class PerpArenaDbContext : DbContext, IUnitOfWork
{
    public PerpArenaDbContext(DbContextOptions<PerpArenaDbContext> options)
        : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<TradingAccount> TradingAccounts => Set<TradingAccount>();

    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();

    public DbSet<Instrument> Instruments => Set<Instrument>();

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<Position> Positions => Set<Position>();

    public DbSet<Trade> Trades => Set<Trade>();

    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<Friendship> Friendships => Set<Friendship>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PerpArenaDbContext).Assembly);
    }
}

using Microsoft.EntityFrameworkCore;
using TradeCore.Application.Abstractions;
using TradeCore.Domain.Accounts;
using TradeCore.Domain.Identity;
using TradeCore.Domain.MarketData;
using TradeCore.Domain.Orders;
using TradeCore.Domain.Portfolio;
using TradeCore.Domain.Social;
using TradeCore.Infrastructure.Persistence.Entities;

namespace TradeCore.Infrastructure.Persistence;

public sealed class TradeCoreDbContext : DbContext, IUnitOfWork
{
    public TradeCoreDbContext(DbContextOptions<TradeCoreDbContext> options)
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
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TradeCoreDbContext).Assembly);
    }
}

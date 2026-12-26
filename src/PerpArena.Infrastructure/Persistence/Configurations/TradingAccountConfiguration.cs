using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PerpArena.Domain.Accounts;
using PerpArena.Domain.Identity;

namespace PerpArena.Infrastructure.Persistence.Configurations;

public sealed class TradingAccountConfiguration : IEntityTypeConfiguration<TradingAccount>
{
    public void Configure(EntityTypeBuilder<TradingAccount> builder)
    {
        builder.ToTable("trading_accounts", table =>
        {
            table.HasCheckConstraint("ck_trading_accounts_available_non_negative", "available_balance >= 0");
            table.HasCheckConstraint("ck_trading_accounts_reserved_non_negative", "reserved_balance >= 0");
            table.HasCheckConstraint("ck_trading_accounts_position_margin_non_negative", "position_margin >= 0");
            table.HasCheckConstraint("ck_trading_accounts_default_leverage_bounds", "default_leverage BETWEEN 1 AND 20");
        });

        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(a => a.UserId).HasColumnName("user_id").IsRequired();
        builder.Property(a => a.Currency).HasColumnName("currency").HasColumnType("char(3)").IsRequired();
        builder.Property(a => a.AvailableBalance).HasColumnName("available_balance").HasPrecision(20, 8).IsRequired();
        builder.Property(a => a.ReservedBalance).HasColumnName("reserved_balance").HasPrecision(20, 8).IsRequired();
        builder.Property(a => a.PositionMargin).HasColumnName("position_margin").HasPrecision(20, 8).HasDefaultValue(0m).IsRequired();
        builder.Property(a => a.DefaultLeverage).HasColumnName("default_leverage").HasDefaultValue(5).IsRequired();
        builder.Property(a => a.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(a => a.UpdatedAt).HasColumnName("updated_at").IsRequired();

        // PostgreSQL xmin system column for optimistic concurrency protection.
        builder.Property<uint>("xmin").IsRowVersion();

        builder.HasOne<User>()
            .WithOne()
            .HasForeignKey<TradingAccount>(a => a.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(a => a.UserId).IsUnique().HasDatabaseName("ux_trading_accounts_user_id");

        builder.Ignore(a => a.TotalBalance);
        builder.Ignore(a => a.DomainEvents);
    }
}

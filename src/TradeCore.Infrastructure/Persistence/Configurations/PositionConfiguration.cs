using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradeCore.Domain.Accounts;
using TradeCore.Domain.MarketData;
using TradeCore.Domain.Portfolio;

namespace TradeCore.Infrastructure.Persistence.Configurations;

public sealed class PositionConfiguration : IEntityTypeConfiguration<Position>
{
    public void Configure(EntityTypeBuilder<Position> builder)
    {
        builder.ToTable("positions", table =>
        {
            table.HasCheckConstraint("ck_positions_leverage_bounds", "leverage BETWEEN 1 AND 20");
            table.HasCheckConstraint("ck_positions_initial_margin_non_negative", "initial_margin >= 0");
            table.HasCheckConstraint("ck_positions_avg_entry_non_negative", "average_entry_price >= 0");
            table.HasCheckConstraint(
                "ck_positions_margin_matches_open_state",
                "(net_quantity = 0 AND initial_margin = 0) OR (net_quantity <> 0 AND initial_margin > 0)");
        });

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(p => p.AccountId).HasColumnName("account_id").IsRequired();
        builder.Property(p => p.InstrumentId).HasColumnName("instrument_id").IsRequired();
        builder.Property(p => p.NetQuantity).HasColumnName("net_quantity").HasPrecision(20, 8).IsRequired();
        builder.Property(p => p.Leverage).HasColumnName("leverage").HasDefaultValue(5).IsRequired();
        builder.Property(p => p.InitialMargin).HasColumnName("initial_margin").HasPrecision(20, 8).HasDefaultValue(0m).IsRequired();
        builder.Property(p => p.AverageEntryPrice).HasColumnName("average_entry_price").HasPrecision(20, 8).IsRequired();
        builder.Property(p => p.CumulativeRealizedPnl).HasColumnName("cumulative_realized_pnl").HasPrecision(20, 8).IsRequired();
        builder.Property(p => p.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(p => p.UpdatedAt).HasColumnName("updated_at").IsRequired();

        // PostgreSQL xmin system column for optimistic concurrency protection.
        builder.Property<uint>("xmin").IsRowVersion();

        builder.HasOne<TradingAccount>()
            .WithMany()
            .HasForeignKey(p => p.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Instrument>()
            .WithMany()
            .HasForeignKey(p => p.InstrumentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(p => new { p.AccountId, p.InstrumentId })
            .IsUnique()
            .HasDatabaseName("ux_positions_account_instrument");

        builder.HasIndex(p => new { p.InstrumentId, p.AccountId })
            .HasFilter("net_quantity <> 0")
            .HasDatabaseName("ix_positions_open_instrument");

        builder.Ignore(p => p.AbsoluteQuantity);
        builder.Ignore(p => p.IsOpen);
        builder.Ignore(p => p.PositionSide);
        builder.Ignore(p => p.DomainEvents);
    }
}

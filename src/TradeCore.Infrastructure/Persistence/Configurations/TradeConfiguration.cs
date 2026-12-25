using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradeCore.Domain.Accounts;
using TradeCore.Domain.MarketData;
using TradeCore.Domain.Orders;
using TradeCore.Domain.Portfolio;

namespace TradeCore.Infrastructure.Persistence.Configurations;

public sealed class TradeConfiguration : IEntityTypeConfiguration<Trade>
{
    public void Configure(EntityTypeBuilder<Trade> builder)
    {
        builder.ToTable("trades", table =>
        {
            table.HasCheckConstraint("ck_trades_quantity_positive", "quantity > 0");
            table.HasCheckConstraint("ck_trades_price_positive", "execution_price > 0");
            table.HasCheckConstraint("ck_trades_gross_non_negative", "gross_amount >= 0");
            table.HasCheckConstraint("ck_trades_fee_non_negative", "fee_amount >= 0");
        });

        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(t => t.SequenceNumber).HasColumnName("sequence_number").UseIdentityByDefaultColumn().IsRequired();
        builder.Property(t => t.OrderId).HasColumnName("order_id").IsRequired();
        builder.Property(t => t.AccountId).HasColumnName("account_id").IsRequired();
        builder.Property(t => t.InstrumentId).HasColumnName("instrument_id").IsRequired();
        builder.Property(t => t.Side).HasColumnName("side").HasConversion<short>().IsRequired();
        builder.Property(t => t.ExecutionPrice).HasColumnName("execution_price").HasPrecision(20, 8).IsRequired();
        builder.Property(t => t.Quantity).HasColumnName("quantity").HasPrecision(20, 8).IsRequired();
        builder.Property(t => t.GrossAmount).HasColumnName("gross_amount").HasPrecision(20, 8).IsRequired();
        builder.Property(t => t.FeeAmount).HasColumnName("fee_amount").HasPrecision(20, 8).IsRequired();
        builder.Property(t => t.RealizedPnl).HasColumnName("realized_pnl").HasPrecision(20, 8).IsRequired();
        builder.Property(t => t.IsLiquidation).HasColumnName("is_liquidation").HasDefaultValue(false).IsRequired();
        builder.Property(t => t.ExecutedAt).HasColumnName("executed_at").IsRequired();

        builder.HasOne<Order>()
            .WithMany()
            .HasForeignKey(t => t.OrderId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<TradingAccount>()
            .WithMany()
            .HasForeignKey(t => t.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Instrument>()
            .WithMany()
            .HasForeignKey(t => t.InstrumentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(t => t.SequenceNumber).IsUnique().HasDatabaseName("ux_trades_sequence_number");
        builder.HasIndex(t => t.OrderId).HasDatabaseName("ix_trades_order_id");
        builder.HasIndex(t => new { t.AccountId, t.ExecutedAt, t.Id })
            .IsDescending(false, true, true)
            .HasDatabaseName("ix_trades_account_executed");
    }
}

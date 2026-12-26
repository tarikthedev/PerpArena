using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PerpArena.Domain.Accounts;
using PerpArena.Domain.MarketData;
using PerpArena.Domain.Orders;

namespace PerpArena.Infrastructure.Persistence.Configurations;

public sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("orders", table =>
        {
            table.HasCheckConstraint("ck_orders_quantity_positive", "quantity > 0");
            table.HasCheckConstraint("ck_orders_filled_qty_bounds", "filled_quantity >= 0 AND filled_quantity <= quantity");
            table.HasCheckConstraint("ck_orders_initial_reserved_non_negative", "initial_reserved_amount >= 0");
            table.HasCheckConstraint("ck_orders_remaining_reserved_non_negative", "remaining_reserved_amount >= 0");
            table.HasCheckConstraint("ck_orders_leverage_bounds", "leverage BETWEEN 1 AND 20");
            table.HasCheckConstraint("ck_orders_limit_price_positive", "limit_price IS NULL OR limit_price > 0");
            table.HasCheckConstraint("ck_orders_stop_price_positive", "stop_price IS NULL OR stop_price > 0");
            table.HasCheckConstraint("ck_orders_effective_cap_price_positive", "effective_cap_price IS NULL OR effective_cap_price > 0");
            table.HasCheckConstraint("ck_orders_limit_requires_limit_price", "order_type <> 2 OR limit_price IS NOT NULL");
            table.HasCheckConstraint("ck_orders_stop_requires_stop_price", "order_type NOT IN (3, 4) OR stop_price IS NOT NULL");
            table.HasCheckConstraint("ck_orders_take_profit_price_positive", "take_profit_price IS NULL OR take_profit_price > 0");
            table.HasCheckConstraint("ck_orders_stop_loss_price_positive", "stop_loss_price IS NULL OR stop_loss_price > 0");
        });

        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(o => o.SequenceNumber).HasColumnName("sequence_number").UseIdentityByDefaultColumn().IsRequired();
        builder.Property(o => o.AccountId).HasColumnName("account_id").IsRequired();
        builder.Property(o => o.InstrumentId).HasColumnName("instrument_id").IsRequired();
        builder.Property(o => o.Side).HasColumnName("side").HasConversion<short>().IsRequired();
        builder.Property(o => o.Type).HasColumnName("order_type").HasConversion<short>().IsRequired();
        builder.Property(o => o.Status).HasColumnName("status").HasConversion<short>().IsRequired();
        builder.Property(o => o.Quantity).HasColumnName("quantity").HasPrecision(20, 8).IsRequired();
        builder.Property(o => o.FilledQuantity).HasColumnName("filled_quantity").HasPrecision(20, 8).IsRequired();
        builder.Property(o => o.LimitPrice).HasColumnName("limit_price").HasPrecision(20, 8);
        builder.Property(o => o.StopPrice).HasColumnName("stop_price").HasPrecision(20, 8);
        builder.Property(o => o.EffectiveCapPrice).HasColumnName("effective_cap_price").HasPrecision(20, 8);
        builder.Property(o => o.TakeProfitPrice).HasColumnName("take_profit_price").HasPrecision(20, 8);
        builder.Property(o => o.StopLossPrice).HasColumnName("stop_loss_price").HasPrecision(20, 8);
        builder.Property(o => o.ParentOrderId).HasColumnName("parent_order_id");
        builder.Property(o => o.OcoGroupId).HasColumnName("oco_group_id");
        builder.Property(o => o.InitialReservedAmount).HasColumnName("initial_reserved_amount").HasPrecision(20, 8).IsRequired();
        builder.Property(o => o.RemainingReservedAmount).HasColumnName("remaining_reserved_amount").HasPrecision(20, 8).IsRequired();
        builder.Property(o => o.Leverage).HasColumnName("leverage").HasDefaultValue(5).IsRequired();
        builder.Property(o => o.ReduceOnly).HasColumnName("reduce_only").HasDefaultValue(false).IsRequired();
        builder.Property(o => o.IsLiquidation).HasColumnName("is_liquidation").HasDefaultValue(false).IsRequired();
        builder.Property(o => o.AverageFillPrice).HasColumnName("average_fill_price").HasPrecision(20, 8);
        builder.Property(o => o.RejectionReason).HasColumnName("rejection_reason").HasMaxLength(500);
        builder.Property(o => o.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(128).IsRequired();
        builder.Property(o => o.TriggeredAt).HasColumnName("triggered_at");
        builder.Property(o => o.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(o => o.UpdatedAt).HasColumnName("updated_at").IsRequired();

        // PostgreSQL xmin system column for optimistic concurrency protection.
        builder.Property<uint>("xmin").IsRowVersion();

        builder.HasOne<TradingAccount>()
            .WithMany()
            .HasForeignKey(o => o.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Instrument>()
            .WithMany()
            .HasForeignKey(o => o.InstrumentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(o => o.SequenceNumber).IsUnique().HasDatabaseName("ux_orders_sequence_number");

        builder.HasIndex(o => new { o.InstrumentId, o.Side, o.Type, o.LimitPrice, o.SequenceNumber })
            .HasFilter("status IN (2, 3)")
            .HasDatabaseName("ix_orders_active_matching");

        builder.HasIndex(o => new { o.InstrumentId, o.Side, o.StopPrice, o.SequenceNumber })
            .HasFilter("status = 1")
            .HasDatabaseName("ix_orders_pending_stop");

        builder.HasIndex(o => new { o.AccountId, o.CreatedAt, o.Id })
            .IsDescending(false, true, true)
            .HasDatabaseName("ix_orders_account_created");

        builder.HasIndex(o => o.OcoGroupId)
            .HasFilter("oco_group_id IS NOT NULL AND status IN (1, 2, 3)")
            .HasDatabaseName("ix_orders_oco_group");

        builder.Ignore(o => o.RemainingQuantity);
        builder.Ignore(o => o.DomainEvents);
    }
}

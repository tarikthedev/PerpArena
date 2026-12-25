using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradeCore.Domain.MarketData;

namespace TradeCore.Infrastructure.Persistence.Configurations;

public sealed class InstrumentConfiguration : IEntityTypeConfiguration<Instrument>
{
    public void Configure(EntityTypeBuilder<Instrument> builder)
    {
        builder.ToTable("instruments", table =>
        {
            table.HasCheckConstraint("ck_instruments_tick_size_positive", "tick_size > 0");
            table.HasCheckConstraint("ck_instruments_lot_size_positive", "lot_size > 0");
            table.HasCheckConstraint("ck_instruments_min_qty_positive", "min_quantity > 0");
            table.HasCheckConstraint("ck_instruments_max_qty_gte_min", "max_quantity >= min_quantity");
            table.HasCheckConstraint("ck_instruments_fee_rate_bounds", "fee_rate >= 0 AND fee_rate < 1");
            table.HasCheckConstraint("ck_instruments_max_leverage_bounds", "max_leverage >= 1 AND max_leverage <= 100");
            table.HasCheckConstraint("ck_instruments_mmr_bounds", "maintenance_margin_rate > 0 AND maintenance_margin_rate < 1");
        });

        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(i => i.Symbol).HasColumnName("symbol").HasMaxLength(20).IsRequired();
        builder.Property(i => i.ExternalSymbol).HasColumnName("external_symbol").HasMaxLength(30).IsRequired();
        builder.Property(i => i.Name).HasColumnName("name").HasMaxLength(120).IsRequired();
        builder.Property(i => i.AssetType).HasColumnName("asset_type").HasConversion<short>().IsRequired();
        builder.Property(i => i.QuoteCurrency).HasColumnName("quote_currency").HasColumnType("char(3)").IsRequired();
        builder.Property(i => i.TickSize).HasColumnName("tick_size").HasPrecision(20, 8).IsRequired();
        builder.Property(i => i.LotSize).HasColumnName("lot_size").HasPrecision(20, 8).IsRequired();
        builder.Property(i => i.MinQuantity).HasColumnName("min_quantity").HasPrecision(20, 8).IsRequired();
        builder.Property(i => i.MaxQuantity).HasColumnName("max_quantity").HasPrecision(20, 8).IsRequired();
        builder.Property(i => i.FeeRate).HasColumnName("fee_rate").HasPrecision(10, 6).IsRequired();
        builder.Property(i => i.MaxLeverage).HasColumnName("max_leverage").HasDefaultValue(20).IsRequired();
        builder.Property(i => i.MaintenanceMarginRate).HasColumnName("maintenance_margin_rate").HasPrecision(10, 6).HasDefaultValue(0.005m).IsRequired();
        builder.Property(i => i.IsActive).HasColumnName("is_active").HasDefaultValue(true).IsRequired();
        builder.Property(i => i.CreatedAt).HasColumnName("created_at").IsRequired();

        builder.HasIndex(i => i.Symbol).IsUnique().HasDatabaseName("ux_instruments_symbol");
    }
}

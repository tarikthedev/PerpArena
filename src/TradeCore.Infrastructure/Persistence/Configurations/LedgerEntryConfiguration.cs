using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradeCore.Domain.Accounts;

namespace TradeCore.Infrastructure.Persistence.Configurations;

public sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> builder)
    {
        builder.ToTable("ledger_entries", table =>
        {
            table.HasCheckConstraint("ck_ledger_entries_available_after_non_negative", "available_balance_after >= 0");
            table.HasCheckConstraint("ck_ledger_entries_reserved_after_non_negative", "reserved_balance_after >= 0");
            table.HasCheckConstraint("ck_ledger_entries_pos_margin_after_non_negative", "position_margin_after >= 0");
        });

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(e => e.SequenceNumber).HasColumnName("sequence_number").UseIdentityByDefaultColumn().IsRequired();
        builder.Property(e => e.AccountId).HasColumnName("account_id").IsRequired();
        builder.Property(e => e.EntryType).HasColumnName("entry_type").HasConversion<short>().IsRequired();
        builder.Property(e => e.AvailableDelta).HasColumnName("available_delta").HasPrecision(20, 8).IsRequired();
        builder.Property(e => e.ReservedDelta).HasColumnName("reserved_delta").HasPrecision(20, 8).IsRequired();
        builder.Property(e => e.PositionMarginDelta).HasColumnName("position_margin_delta").HasPrecision(20, 8).HasDefaultValue(0m).IsRequired();
        builder.Property(e => e.AvailableBalanceAfter).HasColumnName("available_balance_after").HasPrecision(20, 8).IsRequired();
        builder.Property(e => e.ReservedBalanceAfter).HasColumnName("reserved_balance_after").HasPrecision(20, 8).IsRequired();
        builder.Property(e => e.PositionMarginAfter).HasColumnName("position_margin_after").HasPrecision(20, 8).HasDefaultValue(0m).IsRequired();
        builder.Property(e => e.ReferenceType).HasColumnName("reference_type").HasConversion<short>().IsRequired();
        builder.Property(e => e.ReferenceId).HasColumnName("reference_id").IsRequired();
        builder.Property(e => e.Description).HasColumnName("description").HasMaxLength(500);
        builder.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();

        builder.HasOne<TradingAccount>()
            .WithMany()
            .HasForeignKey(e => e.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => e.SequenceNumber).IsUnique().HasDatabaseName("ux_ledger_entries_sequence_number");
        builder.HasIndex(e => new { e.AccountId, e.SequenceNumber })
            .IsDescending(false, true)
            .HasDatabaseName("ix_ledger_entries_account_seq");
    }
}

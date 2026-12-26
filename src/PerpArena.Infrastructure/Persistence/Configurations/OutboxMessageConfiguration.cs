using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PerpArena.Infrastructure.Persistence.Entities;

namespace PerpArena.Infrastructure.Persistence.Configurations;

public sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages", table =>
        {
            table.HasCheckConstraint("ck_outbox_retry_non_negative", "retry_count >= 0");
        });

        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(m => m.SequenceNumber).HasColumnName("sequence_number").UseIdentityByDefaultColumn().IsRequired();
        builder.Property(m => m.EventType).HasColumnName("event_type").HasMaxLength(100).IsRequired();
        builder.Property(m => m.TargetGroup).HasColumnName("target_group").HasMaxLength(120).IsRequired();
        builder.Property(m => m.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
        builder.Property(m => m.OccurredAt).HasColumnName("occurred_at").IsRequired();
        builder.Property(m => m.ProcessedAt).HasColumnName("processed_at");
        builder.Property(m => m.RetryCount).HasColumnName("retry_count").HasDefaultValue(0).IsRequired();
        builder.Property(m => m.LastError).HasColumnName("last_error");

        builder.HasIndex(m => m.SequenceNumber, "ux_outbox_messages_sequence_number")
            .IsUnique();
        builder.HasIndex(m => m.SequenceNumber, "ix_outbox_messages_unprocessed")
            .HasFilter("processed_at IS NULL");
    }
}

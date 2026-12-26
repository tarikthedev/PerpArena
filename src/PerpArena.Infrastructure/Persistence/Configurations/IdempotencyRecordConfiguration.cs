using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PerpArena.Domain.Accounts;
using PerpArena.Infrastructure.Persistence.Entities;

namespace PerpArena.Infrastructure.Persistence.Configurations;

public sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("idempotency_records");

        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(r => r.AccountId).HasColumnName("account_id").IsRequired();
        builder.Property(r => r.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(128).IsRequired();
        builder.Property(r => r.RequestHash).HasColumnName("request_hash").HasColumnType("char(64)").IsRequired();
        builder.Property(r => r.Status).HasColumnName("status").HasConversion<short>().IsRequired();
        builder.Property(r => r.HttpStatusCode).HasColumnName("http_status_code");
        builder.Property(r => r.ResponseBody).HasColumnName("response_body").HasColumnType("jsonb");
        builder.Property(r => r.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(r => r.CompletedAt).HasColumnName("completed_at");
        builder.Property(r => r.ExpiresAt).HasColumnName("expires_at").IsRequired();

        builder.HasOne<TradingAccount>()
            .WithMany()
            .HasForeignKey(r => r.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => new { r.AccountId, r.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("ux_idempotency_account_key");

        builder.HasIndex(r => r.ExpiresAt).HasDatabaseName("ix_idempotency_records_expires_at");
    }
}

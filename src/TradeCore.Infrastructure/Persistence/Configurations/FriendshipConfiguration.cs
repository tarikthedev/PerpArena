using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradeCore.Domain.Identity;
using TradeCore.Domain.Social;

namespace TradeCore.Infrastructure.Persistence.Configurations;

public sealed class FriendshipConfiguration : IEntityTypeConfiguration<Friendship>
{
    public void Configure(EntityTypeBuilder<Friendship> builder)
    {
        builder.ToTable("friendships", table =>
        {
            table.HasCheckConstraint("ck_friendships_no_self", "requester_user_id <> addressee_user_id");
            table.HasCheckConstraint("ck_friendships_canonical_order", "user_low_id < user_high_id");
        });

        builder.HasKey(f => f.Id);
        builder.Property(f => f.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(f => f.RequesterUserId).HasColumnName("requester_user_id").IsRequired();
        builder.Property(f => f.AddresseeUserId).HasColumnName("addressee_user_id").IsRequired();
        builder.Property(f => f.UserLowId).HasColumnName("user_low_id").IsRequired();
        builder.Property(f => f.UserHighId).HasColumnName("user_high_id").IsRequired();
        builder.Property(f => f.Status).HasColumnName("status").HasConversion<short>().IsRequired();
        builder.Property(f => f.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(f => f.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(f => f.RequesterUserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(f => f.AddresseeUserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(f => new { f.UserLowId, f.UserHighId })
            .IsUnique()
            .HasDatabaseName("ux_friendships_pair");

        builder.HasIndex(f => new { f.AddresseeUserId, f.Status })
            .HasDatabaseName("ix_friendships_addressee_status");

        builder.HasIndex(f => new { f.RequesterUserId, f.Status })
            .HasDatabaseName("ix_friendships_requester_status");
    }
}

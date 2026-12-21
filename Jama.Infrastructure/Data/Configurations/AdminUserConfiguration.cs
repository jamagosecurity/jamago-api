using Jama.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jama.Infrastructure.Data.Configurations;

public class AdminUserConfiguration : IEntityTypeConfiguration<AdminUser>
{
    public void Configure(EntityTypeBuilder<AdminUser> builder)
    {
        builder.HasIndex(x => x.Email).IsUnique();

        builder.Property(x => x.Email)
            .HasMaxLength(256)
            .IsRequired();

        builder.Property(x => x.PasswordHash)
            .IsRequired();

        builder.Property(x => x.FullName)
            .HasMaxLength(150)
            .IsRequired();

        builder.Property(x => x.Role)
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(x => x.Designation).HasMaxLength(100);
        builder.Property(x => x.MailboxKeys).HasMaxLength(1000);
        builder.Property(x => x.Phone).HasMaxLength(30);
        builder.Property(x => x.PasswordResetTokenHash).HasMaxLength(64);
        builder.Property(x => x.PhotoKey).HasMaxLength(300);
        builder.Property(x => x.PhotoContentType).HasMaxLength(50);
    }
}

using Jama.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jama.Infrastructure.Data.Configurations;

public sealed class SiteVisitConfiguration : IEntityTypeConfiguration<SiteVisit>
{
    public void Configure(EntityTypeBuilder<SiteVisit> builder)
    {
        builder.ToTable("SiteVisits");
        builder.Property(x => x.Number).HasMaxLength(30).IsRequired();
        builder.HasIndex(x => x.Number).IsUnique();
        builder.Property(x => x.Status).HasMaxLength(20).IsRequired();
        builder.Property(x => x.Kind).HasMaxLength(20).IsRequired().HasDefaultValue("Existing");
        builder.Property(x => x.CustomerName).HasMaxLength(200);
        builder.Property(x => x.ContactPerson).HasMaxLength(200);
        builder.Property(x => x.Phone).HasMaxLength(60);
        builder.Property(x => x.Email).HasMaxLength(200);
        builder.Property(x => x.SiteAddress).HasMaxLength(500);
        builder.Property(x => x.BuildingFloor).HasMaxLength(200);
        builder.Property(x => x.MapPin).HasMaxLength(500);
        builder.Property(x => x.NotesJson).HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.EngineerName).HasMaxLength(200);
        builder.Property(x => x.CustomerRepName).HasMaxLength(200);
        builder.Property(x => x.CreatedByName).HasMaxLength(300).IsRequired();
        builder.Property(x => x.UpdatedByName).HasMaxLength(300);
        builder.HasIndex(x => new { x.CreatedById, x.CreatedAt });
        builder.HasIndex(x => new { x.Status, x.CreatedAt });
    }
}

public sealed class SiteVisitAreaConfiguration : IEntityTypeConfiguration<SiteVisitArea>
{
    public void Configure(EntityTypeBuilder<SiteVisitArea> builder)
    {
        builder.ToTable("SiteVisitAreas");
        builder.Property(x => x.Name).HasMaxLength(100).IsRequired();
        builder.HasOne(x => x.SiteVisit).WithMany(x => x.Areas).HasForeignKey(x => x.SiteVisitId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => x.SiteVisitId);
    }
}

public sealed class SiteVisitItemConfiguration : IEntityTypeConfiguration<SiteVisitItem>
{
    public void Configure(EntityTypeBuilder<SiteVisitItem> builder)
    {
        builder.ToTable("SiteVisitItems");
        builder.Property(x => x.Section).HasMaxLength(20).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(200);
        builder.Property(x => x.Kind).HasMaxLength(40);
        builder.Property(x => x.Condition).HasMaxLength(20);
        builder.Property(x => x.BrandModel).HasMaxLength(200);
        builder.Property(x => x.Spec).HasMaxLength(300);
        builder.Property(x => x.Quantity).HasPrecision(12, 2);
        builder.Property(x => x.Days).HasPrecision(8, 2);
        builder.Property(x => x.StoredAt).HasMaxLength(200);
        builder.Property(x => x.Remarks).HasMaxLength(1000);
        builder.Property(x => x.Notes).HasMaxLength(4000);
        builder.HasOne(x => x.SiteVisit).WithMany(x => x.Items).HasForeignKey(x => x.SiteVisitId).OnDelete(DeleteBehavior.Cascade);
        // A floor's cameras go with it; the screen asks before removing a floor that has any.
        builder.HasOne(x => x.Area).WithMany().HasForeignKey(x => x.AreaId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => x.SiteVisitId);
        builder.HasIndex(x => x.AreaId);
    }
}

public sealed class SiteVisitMediaConfiguration : IEntityTypeConfiguration<SiteVisitMedia>
{
    public void Configure(EntityTypeBuilder<SiteVisitMedia> builder)
    {
        builder.ToTable("SiteVisitMedia");
        builder.Property(x => x.Kind).HasMaxLength(20).IsRequired();
        builder.Property(x => x.Role).HasMaxLength(20);
        builder.Property(x => x.StorageKey).HasMaxLength(400).IsRequired();
        builder.Property(x => x.ContentType).HasMaxLength(120).IsRequired();
        builder.Property(x => x.Transcript).HasMaxLength(8000);
        builder.Property(x => x.TranscriptStatus).HasMaxLength(20);
        builder.Property(x => x.CreatedByName).HasMaxLength(300).IsRequired();
        builder.HasOne(x => x.SiteVisit).WithMany(x => x.Media).HasForeignKey(x => x.SiteVisitId).OnDelete(DeleteBehavior.Cascade);
        // A photo or voice note goes with its camera/item. The handlers delete the stored files themselves.
        builder.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => x.SiteVisitId);
        builder.HasIndex(x => x.ItemId);
    }
}

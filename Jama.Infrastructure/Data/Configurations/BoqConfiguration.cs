using Jama.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jama.Infrastructure.Data.Configurations;

public sealed class BoqConfiguration : IEntityTypeConfiguration<Boq>
{
    public void Configure(EntityTypeBuilder<Boq> builder)
    {
        builder.ToTable("Boqs");

        builder.Property(x => x.BoqNumber).HasMaxLength(30).IsRequired();
        builder.Property(x => x.ProjectName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.SiteLocation).HasMaxLength(200);
        builder.Property(x => x.ClientName).HasMaxLength(200);
        builder.Property(x => x.ContactNumber).HasMaxLength(40);
        builder.Property(x => x.PreparedByName).HasMaxLength(200);
        builder.Property(x => x.Notes).HasMaxLength(2000);
        builder.Property(x => x.TermsAndConditions).HasMaxLength(4000);
        builder.Property(x => x.TermsAndConditionsAr).HasMaxLength(4000);
        builder.Property(x => x.ContractText).HasMaxLength(12000);
        builder.Property(x => x.ContractCreatedByName).HasMaxLength(300);
        builder.Property(x => x.ContractUpdatedByName).HasMaxLength(300);
        builder.Property(x => x.ApprovedByName).HasMaxLength(200);
        builder.Property(x => x.RejectedByName).HasMaxLength(200);
        builder.Property(x => x.RejectionReason).HasMaxLength(1000);
        builder.Property(x => x.DeletedByName).HasMaxLength(200);

        // Soft delete: a deleted quotation disappears from every query. Code that must still see it (the next-number
        // lookup) opts out with IgnoreQueryFilters.
        builder.HasQueryFilter(x => !x.IsDeleted);

        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.Total).HasPrecision(18, 2);
        builder.Property(x => x.SpecialDiscount).HasPrecision(18, 2);
        builder.Property(x => x.GrandTotal).HasPrecision(18, 2);

        // The reference may already be circulating, so no two may share one. Also
        // the backstop for two writers allocating a number at the same moment.
        builder.HasIndex(x => x.BoqNumber).IsUnique();
        builder.HasIndex(x => x.PreparedById);
        builder.HasIndex(x => new { x.Kind, x.CreatedAt });
        // The approval queue and the two admin lists are all "this status,
        // newest first", which is the whole of what this index is for.
        builder.HasIndex(x => new { x.Status, x.CreatedAt });

        // Cascade, unlike the soft link a line keeps to its stock item: the trail
        // is part of the quotation rather than a reference to something else, and
        // orphan history rows describe a document nobody can open.
        builder.HasMany(x => x.ApprovalEvents)
            .WithOne(x => x.Boq)
            .HasForeignKey(x => x.BoqId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(x => x.Sections)
            .WithOne(x => x.Boq)
            .HasForeignKey(x => x.BoqId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class BoqSectionConfiguration : IEntityTypeConfiguration<BoqSection>
{
    public void Configure(EntityTypeBuilder<BoqSection> builder)
    {
        builder.ToTable("BoqSections");

        builder.Property(x => x.Title).HasMaxLength(200).IsRequired();
        builder.HasIndex(x => new { x.BoqId, x.SortOrder });
        builder.HasQueryFilter(x => !x.Boq.IsDeleted);

        builder.HasMany(x => x.Lines)
            .WithOne(x => x.Section)
            .HasForeignKey(x => x.BoqSectionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class BoqLineConfiguration : IEntityTypeConfiguration<BoqLine>
{
    public void Configure(EntityTypeBuilder<BoqLine> builder)
    {
        builder.ToTable("BoqLines");
        builder.HasQueryFilter(x => !x.Section.Boq.IsDeleted);

        builder.Property(x => x.ItemName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.ModelNo).HasMaxLength(120);
        builder.Property(x => x.Brand).HasMaxLength(120);
        // 60 to match the Cameras column it is copied from.
        builder.Property(x => x.Type).HasMaxLength(60);
        builder.Property(x => x.Uom).HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.Property(x => x.Quantity).HasPrecision(14, 2);
        builder.Property(x => x.UnitRate).HasPrecision(18, 2);
        builder.Property(x => x.CatalogueRate).HasPrecision(18, 2);
        builder.Property(x => x.LineTotal).HasPrecision(18, 2);
        // Same lengths as the copied columns they stand in for.
        builder.Property(x => x.ModelNoOverride).HasMaxLength(120);
        builder.Property(x => x.TypeOverride).HasMaxLength(60);
        builder.Ignore(x => x.PrintedModelNo);
        builder.Ignore(x => x.PrintedType);
        // 500 to match the Cameras description columns it stands in for.
        builder.Property(x => x.DescriptionOverride).HasMaxLength(500);
        builder.Property(x => x.DescriptionArOverride).HasMaxLength(500);

        // Same shape the Cameras table stores these in, so a copied value and its
        // source read identically in psql: the enum NAME, and 8,3 for a bitrate.
        builder.Property(x => x.Resolution).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.BitrateMbps).HasPrecision(8, 3);

        builder.HasIndex(x => new { x.BoqSectionId, x.SortOrder });

        // SetNull, not Cascade: retiring a stock item must never delete lines off
        // a bill someone has approved. The line keeps its copied detail and rate.
        builder.HasOne(x => x.Camera)
            .WithMany()
            .HasForeignKey(x => x.CameraId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

/// <summary>
/// The approval trail. Append-only in practice — nothing in the application
/// updates or deletes a row — so there is no concurrency token and no soft
/// delete here.
/// </summary>
public sealed class BoqApprovalEventConfiguration : IEntityTypeConfiguration<BoqApprovalEvent>
{
    public void Configure(EntityTypeBuilder<BoqApprovalEvent> builder)
    {
        builder.ToTable("BoqApprovalEvents");
        builder.HasQueryFilter(x => !x.Boq.IsDeleted);

        builder.Property(x => x.Action).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.ActorName).HasMaxLength(200);
        builder.Property(x => x.Reason).HasMaxLength(1000);

        // Read as "this quotation's trail, oldest first", every time.
        builder.HasIndex(x => new { x.BoqId, x.CreatedAt });
    }
}

public sealed class ContractChangeConfiguration : IEntityTypeConfiguration<ContractChange>
{
    public void Configure(EntityTypeBuilder<ContractChange> builder)
    {
        builder.ToTable("ContractChanges");
        builder.Property(x => x.BoqNumber).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Action).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.ByName).HasMaxLength(300).IsRequired();
        builder.HasIndex(x => new { x.BoqId, x.CreatedAt });
    }
}

using Jama.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jama.Infrastructure.Data.Configurations;

// The EyeOnTask archive: read-only copies of the old system's invoices and quotations. Long texts (descriptions,
// terms, notes) are unbounded text so nothing from the old system is cut. Quantities and unit prices keep four
// decimals (the old system stored e.g. 402.2666); money totals keep two.

public sealed class ArchivedInvoiceConfiguration : IEntityTypeConfiguration<ArchivedInvoice>
{
    public void Configure(EntityTypeBuilder<ArchivedInvoice> builder)
    {
        builder.ToTable("ArchivedInvoices");
        builder.Property(x => x.Source).HasMaxLength(30).IsRequired();
        builder.Property(x => x.SourceId).HasMaxLength(60).IsRequired();
        builder.HasIndex(x => new { x.Source, x.SourceId }).IsUnique();
        builder.Property(x => x.Number).HasMaxLength(40).IsRequired();
        builder.HasIndex(x => x.Number);
        builder.HasIndex(x => x.InvoiceDate);
        builder.Property(x => x.ClientName).HasMaxLength(300).IsRequired();
        builder.Property(x => x.ContactPerson).HasMaxLength(300);
        builder.Property(x => x.ContactNumber).HasMaxLength(60);
        builder.Property(x => x.Email).HasMaxLength(256);
        builder.Property(x => x.QuoteNumber).HasMaxLength(40);
        builder.Property(x => x.PoNumber).HasMaxLength(120);
        builder.Property(x => x.PaymentStatus).HasMaxLength(30).IsRequired();
        builder.Property(x => x.IssuedByName).HasMaxLength(200);
        builder.Property(x => x.UpdatedByName).HasMaxLength(200);
        builder.Property(x => x.SourceTypeCode).HasMaxLength(20);
        foreach (var money in new[] { nameof(ArchivedInvoice.Subtotal), nameof(ArchivedInvoice.Discount), nameof(ArchivedInvoice.Tax),
                     nameof(ArchivedInvoice.RoundOff), nameof(ArchivedInvoice.NetTotal), nameof(ArchivedInvoice.Paid), nameof(ArchivedInvoice.BalanceDue) })
            builder.Property(money).HasPrecision(18, 2);

        builder.HasMany(x => x.Lines)
            .WithOne(x => x.ArchivedInvoice)
            .HasForeignKey(x => x.ArchivedInvoiceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ArchivedInvoiceLineConfiguration : IEntityTypeConfiguration<ArchivedInvoiceLine>
{
    public void Configure(EntityTypeBuilder<ArchivedInvoiceLine> builder)
    {
        builder.ToTable("ArchivedInvoiceLines");
        builder.Property(x => x.Description).IsRequired();
        builder.Property(x => x.Brand).HasMaxLength(200);
        builder.Property(x => x.Model).HasMaxLength(200);
        builder.Property(x => x.Unit).HasMaxLength(40);
        builder.Property(x => x.Quantity).HasPrecision(18, 4);
        builder.Property(x => x.UnitPrice).HasPrecision(18, 4);
        builder.Property(x => x.DiscountPercent).HasPrecision(7, 4);
        builder.Property(x => x.Total).HasPrecision(18, 2);
        builder.Property(x => x.SupplierCost).HasPrecision(18, 2);
        builder.Property(x => x.Picture).HasMaxLength(300);
        builder.Property(x => x.SourceItemId).HasMaxLength(60);
        builder.HasIndex(x => new { x.ArchivedInvoiceId, x.Number });
    }
}

public sealed class ArchivedQuotationConfiguration : IEntityTypeConfiguration<ArchivedQuotation>
{
    public void Configure(EntityTypeBuilder<ArchivedQuotation> builder)
    {
        builder.ToTable("ArchivedQuotations");
        builder.Property(x => x.Source).HasMaxLength(30).IsRequired();
        builder.Property(x => x.SourceId).HasMaxLength(60).IsRequired();
        builder.HasIndex(x => new { x.Source, x.SourceId }).IsUnique();
        // Not unique: the old system gave one number (JMQ002082) to two different quotations.
        builder.Property(x => x.QuoteNumber).HasMaxLength(40).IsRequired();
        builder.HasIndex(x => x.QuoteNumber);
        builder.HasIndex(x => x.IssueDate);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.SourceStatus).HasMaxLength(40);
        builder.Property(x => x.CustomerName).HasMaxLength(300).IsRequired();
        builder.Property(x => x.ContactPerson).HasMaxLength(300);
        builder.Property(x => x.SiteLocation).HasMaxLength(300);
        builder.Property(x => x.CustomerPhone).HasMaxLength(60);
        builder.Property(x => x.CustomerPhone2).HasMaxLength(60);
        builder.Property(x => x.CustomerEmail).HasMaxLength(256);
        builder.Property(x => x.PoNumber).HasMaxLength(120);
        builder.Property(x => x.PreparedByName).HasMaxLength(200);
        builder.Property(x => x.UpdatedByName).HasMaxLength(200);
        builder.Property(x => x.AdvancePercent).HasPrecision(7, 2);
        foreach (var money in new[] { nameof(ArchivedQuotation.Subtotal), nameof(ArchivedQuotation.DiscountTotal), nameof(ArchivedQuotation.TaxTotal),
                     nameof(ArchivedQuotation.TotalBeforeDiscount), nameof(ArchivedQuotation.SpecialDiscount), nameof(ArchivedQuotation.GrandTotal),
                     nameof(ArchivedQuotation.AdvancePaid) })
            builder.Property(money).HasPrecision(18, 2);

        builder.HasMany(x => x.Lines)
            .WithOne(x => x.ArchivedQuotation)
            .HasForeignKey(x => x.ArchivedQuotationId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(x => x.History)
            .WithOne(x => x.ArchivedQuotation)
            .HasForeignKey(x => x.ArchivedQuotationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ArchivedQuotationLineConfiguration : IEntityTypeConfiguration<ArchivedQuotationLine>
{
    public void Configure(EntityTypeBuilder<ArchivedQuotationLine> builder)
    {
        builder.ToTable("ArchivedQuotationLines");
        builder.Property(x => x.ItemName).IsRequired();
        builder.Property(x => x.ModelNo).HasMaxLength(200);
        builder.Property(x => x.Brand).HasMaxLength(200);
        builder.Property(x => x.Unit).HasMaxLength(40);
        builder.Property(x => x.Quantity).HasPrecision(18, 4);
        builder.Property(x => x.UnitRate).HasPrecision(18, 4);
        builder.Property(x => x.DiscountPercent).HasPrecision(7, 4);
        builder.Property(x => x.TaxAmount).HasPrecision(18, 2);
        builder.Property(x => x.LineTotal).HasPrecision(18, 2);
        builder.Property(x => x.SupplierCost).HasPrecision(18, 2);
        builder.Property(x => x.Picture).HasMaxLength(300);
        builder.Property(x => x.SourceItemId).HasMaxLength(60);
        builder.HasIndex(x => new { x.ArchivedQuotationId, x.SortOrder });
    }
}

public sealed class ArchivedQuotationEventConfiguration : IEntityTypeConfiguration<ArchivedQuotationEvent>
{
    public void Configure(EntityTypeBuilder<ArchivedQuotationEvent> builder)
    {
        builder.ToTable("ArchivedQuotationEvents");
        builder.Property(x => x.Status).HasMaxLength(40);
        builder.Property(x => x.ByName).HasMaxLength(200);
        builder.HasIndex(x => new { x.ArchivedQuotationId, x.SortOrder });
    }
}

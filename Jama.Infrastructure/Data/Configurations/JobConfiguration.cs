using Jama.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jama.Infrastructure.Data.Configurations;

/// <summary>
/// The columns every kind of job shares (MOI, Non-MOI). Each kind keeps its own tables — "MoiJobs", "MoiJobLines"…
/// — and its own name for the column that links a line, event or payment to its job ("MoiJobId", "NonMoiJobId").
/// </summary>
internal static class JobConfiguration
{
    public static void ConfigureJob<TJob, TLine, TEvent, TPayment>(EntityTypeBuilder<TJob> builder, string table)
        where TJob : JobBase<TLine, TEvent, TPayment>
        where TLine : JobLineBase<TJob>
        where TEvent : JobEventBase<TJob>
        where TPayment : JobPaymentBase<TJob>
    {
        // The same pin guard a DIA site carries: half a pin, or one out of range,
        // sends a technician to the wrong place.
        builder.ToTable(table, t => t.HasCheckConstraint(
            $"CK_{table}_SitePin",
            """("Latitude" IS NULL) = ("Longitude" IS NULL) AND ("Latitude" IS NULL OR ("Latitude" BETWEEN -90 AND 90 AND "Longitude" BETWEEN -180 AND 180))"""));

        builder.Property(x => x.JobNumber).HasMaxLength(40).IsRequired();
        builder.HasIndex(x => x.JobNumber).IsUnique();
        builder.Property(x => x.CustomerName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.CustomerNumber).HasMaxLength(100).IsRequired();
        builder.Property(x => x.Location).HasMaxLength(300).IsRequired();
        builder.Property(x => x.DescriptionEn).HasMaxLength(2000).IsRequired();
        builder.Property(x => x.DescriptionAr).HasMaxLength(2000);
        builder.Property(x => x.AssignedToName).HasMaxLength(300).IsRequired();

        builder.HasIndex(x => x.AssignedToId);

        builder.Property(x => x.Status).HasMaxLength(20).IsRequired().HasDefaultValue("Assigned");
        builder.Property(x => x.WorkTotal).HasPrecision(12, 2);
        builder.Property(x => x.Discount).HasPrecision(12, 2);
        builder.Property(x => x.AmountPayable).HasPrecision(12, 2);
        builder.Property(x => x.CustomerEmail).HasMaxLength(320);
        builder.Property(x => x.AssignedByName).HasMaxLength(300).IsRequired().HasDefaultValue(string.Empty);
        builder.Property(x => x.ClosedByName).HasMaxLength(300);
        builder.Property(x => x.SentFromAccount).HasMaxLength(40);
        builder.Property(x => x.BillToken).HasMaxLength(64);
        builder.HasIndex(x => x.BillToken).IsUnique();
        builder.Property(x => x.BillRevision).HasDefaultValue(1);
        builder.Property(x => x.ClientDecision).HasMaxLength(20);
        builder.Property(x => x.ClientMessage).HasMaxLength(2000);
        builder.Property(x => x.ClientResponderName).HasMaxLength(200);
        builder.Property(x => x.CompletionNotes).HasMaxLength(1000);
        builder.HasMany(x => x.Events).WithOne(x => x.Job).HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(x => x.Lines).WithOne(x => x.Job).HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(x => x.Payments).WithOne(x => x.Job).HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Cascade);
    }

    /// <summary>The table, the job link (under the table's own column name) and its index.</summary>
    public static void ConfigureChild<TChild, TJob>(EntityTypeBuilder<TChild> builder, string table, string jobIdColumn)
        where TChild : JobChild<TJob>
        where TJob : JobBase
    {
        builder.ToTable(table);
        builder.Property(x => x.JobId).HasColumnName(jobIdColumn);
        builder.HasIndex(x => x.JobId);
    }

    public static void ConfigureLine<TLine, TJob>(EntityTypeBuilder<TLine> builder, string table, string jobIdColumn)
        where TLine : JobLineBase<TJob>
        where TJob : JobBase
    {
        ConfigureChild<TLine, TJob>(builder, table, jobIdColumn);
        builder.Property(x => x.Category).HasMaxLength(100).IsRequired();
        builder.Property(x => x.IssueType).HasMaxLength(200).IsRequired();
        builder.Property(x => x.UnitFee).HasPrecision(12, 2);
        builder.Property(x => x.LineTotal).HasPrecision(12, 2);
    }

    public static void ConfigureEvent<TEvent, TJob>(EntityTypeBuilder<TEvent> builder, string table, string jobIdColumn)
        where TEvent : JobEventBase<TJob>
        where TJob : JobBase
    {
        ConfigureChild<TEvent, TJob>(builder, table, jobIdColumn);
        builder.Property(x => x.Action).HasMaxLength(20).IsRequired();
        builder.Property(x => x.ActorName).HasMaxLength(300).IsRequired();
        builder.Property(x => x.Note).HasMaxLength(2000);
        builder.Property(x => x.AmountPayable).HasPrecision(12, 2);
    }

    public static void ConfigurePayment<TPayment, TJob>(EntityTypeBuilder<TPayment> builder, string table, string jobIdColumn)
        where TPayment : JobPaymentBase<TJob>
        where TJob : JobBase
    {
        ConfigureChild<TPayment, TJob>(builder, table, jobIdColumn);
        builder.Property(x => x.Method).HasMaxLength(10).IsRequired();
        builder.Property(x => x.Amount).HasPrecision(12, 2);
        builder.Property(x => x.CollectedByName).HasMaxLength(300);
        builder.Property(x => x.Note).HasMaxLength(500);
        builder.Property(x => x.ReceiptFileName).HasMaxLength(260);
        builder.Property(x => x.ReceiptStorageKey).HasMaxLength(400);
        builder.Property(x => x.ReceiptContentType).HasMaxLength(120);
        builder.Property(x => x.RecordedByName).HasMaxLength(300).IsRequired();
        builder.HasOne<CashHandover>().WithMany().HasForeignKey(x => x.CashHandoverId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.ReceivedOn);
        builder.HasIndex(x => x.CashHandoverId);
    }
}

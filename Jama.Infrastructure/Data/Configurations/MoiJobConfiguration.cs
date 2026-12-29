using Jama.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jama.Infrastructure.Data.Configurations;

public sealed class MoiJobConfiguration : IEntityTypeConfiguration<MoiJob>
{
    /// <summary>The name the MOI line, event and payment tables give the column that links them to their job.</summary>
    internal const string JobIdColumn = "MoiJobId";

    public void Configure(EntityTypeBuilder<MoiJob> builder) =>
        JobConfiguration.ConfigureJob<MoiJob, MoiJobLine, MoiJobEvent, MoiJobPayment>(builder, "MoiJobs");
}

public sealed class MoiJobLineConfiguration : IEntityTypeConfiguration<MoiJobLine>
{
    public void Configure(EntityTypeBuilder<MoiJobLine> builder) =>
        JobConfiguration.ConfigureLine<MoiJobLine, MoiJob>(builder, "MoiJobLines", MoiJobConfiguration.JobIdColumn);
}

public sealed class MoiJobEventConfiguration : IEntityTypeConfiguration<MoiJobEvent>
{
    public void Configure(EntityTypeBuilder<MoiJobEvent> builder) =>
        JobConfiguration.ConfigureEvent<MoiJobEvent, MoiJob>(builder, "MoiJobEvents", MoiJobConfiguration.JobIdColumn);
}

public sealed class MoiJobPaymentConfiguration : IEntityTypeConfiguration<MoiJobPayment>
{
    public void Configure(EntityTypeBuilder<MoiJobPayment> builder) =>
        JobConfiguration.ConfigurePayment<MoiJobPayment, MoiJob>(builder, "MoiJobPayments", MoiJobConfiguration.JobIdColumn);
}

public sealed class MoiJobDocumentConfiguration : IEntityTypeConfiguration<MoiJobDocument>
{
    public void Configure(EntityTypeBuilder<MoiJobDocument> builder)
    {
        builder.ToTable("MoiJobDocuments");
        builder.Property(x => x.Kind).HasMaxLength(20).IsRequired();
        builder.Property(x => x.FileName).HasMaxLength(260).IsRequired();
        builder.Property(x => x.StorageKey).HasMaxLength(400).IsRequired();
        builder.Property(x => x.ContentType).HasMaxLength(120).IsRequired();
        builder.Property(x => x.UploadedByName).HasMaxLength(300).IsRequired();
        builder.HasOne(x => x.MoiJob).WithMany(x => x.Documents).HasForeignKey(x => x.MoiJobId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => x.MoiJobId);
    }
}

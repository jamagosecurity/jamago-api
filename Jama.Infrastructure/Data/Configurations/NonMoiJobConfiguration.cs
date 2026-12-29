using Jama.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jama.Infrastructure.Data.Configurations;

public sealed class NonMoiJobConfiguration : IEntityTypeConfiguration<NonMoiJob>
{
    /// <summary>The name the Non-MOI line, event and payment tables give the column that links them to their job.</summary>
    internal const string JobIdColumn = "NonMoiJobId";

    public void Configure(EntityTypeBuilder<NonMoiJob> builder) =>
        JobConfiguration.ConfigureJob<NonMoiJob, NonMoiJobLine, NonMoiJobEvent, NonMoiJobPayment>(builder, "NonMoiJobs");
}

public sealed class NonMoiJobLineConfiguration : IEntityTypeConfiguration<NonMoiJobLine>
{
    public void Configure(EntityTypeBuilder<NonMoiJobLine> builder) =>
        JobConfiguration.ConfigureLine<NonMoiJobLine, NonMoiJob>(builder, "NonMoiJobLines", NonMoiJobConfiguration.JobIdColumn);
}

public sealed class NonMoiJobEventConfiguration : IEntityTypeConfiguration<NonMoiJobEvent>
{
    public void Configure(EntityTypeBuilder<NonMoiJobEvent> builder) =>
        JobConfiguration.ConfigureEvent<NonMoiJobEvent, NonMoiJob>(builder, "NonMoiJobEvents", NonMoiJobConfiguration.JobIdColumn);
}

public sealed class NonMoiJobPaymentConfiguration : IEntityTypeConfiguration<NonMoiJobPayment>
{
    public void Configure(EntityTypeBuilder<NonMoiJobPayment> builder) =>
        JobConfiguration.ConfigurePayment<NonMoiJobPayment, NonMoiJob>(builder, "NonMoiJobPayments", NonMoiJobConfiguration.JobIdColumn);
}

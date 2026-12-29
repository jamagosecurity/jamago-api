using Jama.Application.Common.Interfaces;
using Jama.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Jobs;

/// <summary>One priced issue on a price list, whichever list it comes from.</summary>
public sealed record PriceListItem(string Category, string Name, decimal Price);

/// <summary>
/// What makes one kind of job (MOI, Non-MOI) different from the other. Everything else — issuing, completing, billing,
/// the client's answer, payments — is the same code, in this folder, run with the kind's own tables and settings.
/// </summary>
public abstract class JobKind<TJob, TLine, TEvent, TPayment>
    where TJob : JobBase<TLine, TEvent, TPayment>
    where TLine : JobLineBase<TJob>, new()
    where TEvent : JobEventBase<TJob>, new()
    where TPayment : JobPaymentBase<TJob>, new()
{
    /// <summary>How staff call this kind of job: "MOI" or "Non-MOI".</summary>
    public abstract string Name { get; }

    /// <summary>The start of every job number, e.g. "MOJ-".</summary>
    public abstract string NumberPrefix { get; }

    /// <summary>The client's bill page on the public site, before the token: "moi-bill" or "bill".</summary>
    public abstract string BillPagePath { get; }

    /// <summary>The storage folder for payment receipts.</summary>
    public abstract string ReceiptFolder { get; }

    /// <summary>The permission a technician needs to see this kind of job in their portal; null when every technician does.</summary>
    public virtual string? TechnicianPermission => null;

    /// <summary>A category as the client reads it on the bill.</summary>
    public abstract string CategoryLabel(string category);

    /// <summary>The price list the technician's work is priced from when he completes a job.</summary>
    public abstract Task<List<PriceListItem>> PriceListAsync(IApplicationDbContext context, CancellationToken cancellationToken);

    /// <summary>Everything a job's page shows. A kind with more to show adds it here.</summary>
    public virtual IQueryable<TJob> WithDetails(IQueryable<TJob> jobs) =>
        jobs.Include(x => x.Lines).Include(x => x.Events).Include(x => x.Payments);

    /// <summary>The files attached to a job, for a kind that has them; null otherwise.</summary>
    public virtual IReadOnlyList<JobDocumentDto>? Documents(TJob job) => null;
}

using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Application.Jobs;
using Jama.Application.MoiJobs.Services;
using Jama.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.MoiJobs;

/// <summary>
/// MOI jobs: numbered MOJ-…, priced from the MOI price list, and only for technicians who may do MOI work. The admin can
/// attach files (drawing, BOQ, storage calculation) for the technician.
/// </summary>
public sealed class MoiJobKind : JobKind<MoiJob, MoiJobLine, MoiJobEvent, MoiJobPayment>
{
    public static readonly MoiJobKind Instance = new();

    private MoiJobKind() { }

    public override string Name => "MOI";
    public override string NumberPrefix => "MOJ-";
    public override string BillPagePath => "moi-bill";
    public override string ReceiptFolder => "moi-payments";

    /// <summary>A technician sees MOI jobs only with moijob.work (explicit or from the role).</summary>
    public override string? TechnicianPermission => Permissions.MoiJobWork;

    public override string CategoryLabel(string category) => MoiServiceCategories.Label(category);

    public override Task<List<PriceListItem>> PriceListAsync(IApplicationDbContext context, CancellationToken cancellationToken) =>
        context.MoiServiceItems.AsNoTracking().Select(i => new PriceListItem(i.Category, i.Name, i.Price)).ToListAsync(cancellationToken);

    public override IQueryable<MoiJob> WithDetails(IQueryable<MoiJob> jobs) => base.WithDetails(jobs).Include(x => x.Documents);

    public override IReadOnlyList<JobDocumentDto> Documents(MoiJob job) =>
        job.Documents.OrderBy(d => MoiJobDocuments.KindOrder(d.Kind)).ThenBy(d => d.CreatedAt).Select(MoiJobDocuments.ToDto).ToList();
}

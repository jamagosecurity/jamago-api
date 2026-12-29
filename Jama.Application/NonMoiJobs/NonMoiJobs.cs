using Jama.Application.Common.Interfaces;
using Jama.Application.Jobs;
using Jama.Application.Maintenance;
using Jama.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.NonMoiJobs;

/// <summary>Non-MOI jobs: numbered NMJ-…, priced from the Non-MOI (maintenance) price list, for any technician.</summary>
public sealed class NonMoiJobKind : JobKind<NonMoiJob, NonMoiJobLine, NonMoiJobEvent, NonMoiJobPayment>
{
    public static readonly NonMoiJobKind Instance = new();

    private NonMoiJobKind() { }

    public override string Name => "Non-MOI";
    public override string NumberPrefix => "NMJ-";
    public override string BillPagePath => "bill";
    public override string ReceiptFolder => "nonmoi-payments";

    public override string CategoryLabel(string category) => MaintenanceCategories.Label(category);

    public override Task<List<PriceListItem>> PriceListAsync(IApplicationDbContext context, CancellationToken cancellationToken) =>
        context.MaintenanceCatalogueItems.AsNoTracking().Select(i => new PriceListItem(i.Category, i.Name, i.Price)).ToListAsync(cancellationToken);
}

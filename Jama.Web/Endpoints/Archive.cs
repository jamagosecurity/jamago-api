using Jama.Application.Archive.Queries;
using Jama.Application.Common;
using Jama.Application.Common.Models;
using Jama.Web.Infrastructure;
using MediatR;

namespace Jama.Web.Endpoints;

/// <summary>
/// The EyeOnTask archive: the invoices and quotations from the system Jama Go used before, read-only. For
/// administrators, the office administrator, the accountant and anyone who may view all quotations.
/// </summary>
public sealed class Archive : EndpointGroupBase
{
    public override void Map(WebApplication app)
    {
        app.MapGroup(this)
            .MapGet(GetInvoices, "invoices", permission: AuthorizationPolicies.ArchiveRead)
            .MapGet(GetInvoice, "invoices/{id:guid}", permission: AuthorizationPolicies.ArchiveRead)
            .MapGet(GetQuotations, "quotations", permission: AuthorizationPolicies.ArchiveRead)
            .MapGet(GetQuotation, "quotations/{id:guid}", permission: AuthorizationPolicies.ArchiveRead);
    }

    private static IResult Reply<T>(ApiResult<T> result) => result.Succeeded ? Results.Ok(result) : Results.NotFound(result);

    public async Task<IResult> GetInvoices(ISender sender, [AsParameters] GetArchivedInvoicesQuery query, CancellationToken ct) =>
        Reply(await sender.Send(query, ct));

    public async Task<IResult> GetInvoice(ISender sender, Guid id, CancellationToken ct) =>
        Reply(await sender.Send(new GetArchivedInvoiceQuery(id), ct));

    public async Task<IResult> GetQuotations(ISender sender, [AsParameters] GetArchivedQuotationsQuery query, CancellationToken ct) =>
        Reply(await sender.Send(query, ct));

    public async Task<IResult> GetQuotation(ISender sender, Guid id, CancellationToken ct) =>
        Reply(await sender.Send(new GetArchivedQuotationQuery(id), ct));
}

using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Boqs.Queries.GetBoqs;

/// <summary>
/// Bound with [AsParameters]. Every optional parameter must be nullable: a
/// non-nullable value type is treated as a REQUIRED query parameter and the
/// property initialiser is never consulted.
/// </summary>
public sealed record GetBoqsQuery : IRequest<ApiResult<PaginatedResult<BoqListItemDto>>>
{
    public int? PageNumber { get; init; }
    public int? PageSize { get; init; }
    /// <summary>Matches on BOQ number, project, site or client.</summary>
    public string? Search { get; init; }
    public BoqStatus? Status { get; init; }
    /// <summary>True to list only the signed-in user's own BOQs.</summary>
    public bool? MineOnly { get; init; }

    /// <summary>True lists the Non-MOI &amp; Villa book; false or omitted, the MOI book.</summary>
    public bool? Projects { get; init; }

    /// <summary>Narrows the projects book to Non-MOI or Villa only.</summary>
    public BoqKind? Kind { get; init; }
}

public sealed class GetBoqsQueryHandler(IApplicationDbContext context, ICurrentUser actor)
    : IRequestHandler<GetBoqsQuery, ApiResult<PaginatedResult<BoqListItemDto>>>
{
    public async Task<ApiResult<PaginatedResult<BoqListItemDto>>> Handle(
        GetBoqsQuery request,
        CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.PageNumber ?? 1);
        var size = Math.Clamp(request.PageSize ?? 20, 1, 100);

        var query = request.Projects == true
            ? context.Boqs.AsNoTracking().Where(x => x.Kind != BoqKind.Moi)
            : context.Boqs.AsNoTracking().Where(x => x.Kind == BoqKind.Moi);

        if (request.Kind is { } kind)
            query = query.Where(x => x.Kind == kind);

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim().ToLower();
            query = query.Where(x => x.BoqNumber.ToLower().Contains(search)
                || x.ProjectName.ToLower().Contains(search)
                || (x.SiteLocation != null && x.SiteLocation.ToLower().Contains(search))
                || (x.ClientName != null && x.ClientName.ToLower().Contains(search)));
        }

        if (request.Status is { } status)
            query = query.Where(x => x.Status == status);

        // Privacy boundary, not a convenience filter: before Approved, a row is
        // nobody's business but its author's, whoever can approve it, or
        // whoever holds boq.viewAll — see BoqVisibility.CanSee, which this
        // mirrors for the list query (a per-row method call does not
        // translate to SQL, so the same rule is expressed inline here).
        if (!actor.Has(Permissions.BoqApprove) && !actor.Has(Permissions.BoqViewAll))
            query = query.Where(x => x.Status == BoqStatus.Approved || x.PreparedById == actor.UserId);

        if (request.MineOnly == true)
            query = query.Where(x => x.PreparedById == actor.UserId);

        var total = await query.CountAsync(cancellationToken);

        // Newest first: a BOQ list is a worklist, and the one just written is the
        // one most likely to be wanted again.
        var items = await query
            .OrderByDescending(x => x.CreatedAt)
            .Skip((page - 1) * size)
            .Take(size)
            .Select(x => new BoqListItemDto(
                x.Id,
                x.BoqNumber,
                x.ProjectName,
                x.SiteLocation,
                x.ClientName,
                x.ContactNumber,
                x.IssueDate,
                x.Status,
                x.Total,
                x.SpecialDiscount,
                x.GrandTotal,
                x.SubmittedAt,
                x.ApprovedByName,
                x.ApprovedAt,
                x.RejectedByName,
                x.RejectedAt,
                x.RejectionReason,
                x.ApprovalEvents.Count(e => e.Action == BoqApprovalAction.Rejected),
                x.ApprovalEvents.Count(e => e.Action == BoqApprovalAction.Submitted),
                x.Sections.Count,
                x.Sections.Sum(s => s.Lines.Count),
                x.PreparedByName,
                x.CreatedAt)
            { Kind = x.Kind })
            .ToListAsync(cancellationToken);

        var totalPages = size == 0 ? 0 : (int)Math.Ceiling(total / (double)size);

        return ApiResult<PaginatedResult<BoqListItemDto>>.Success(
            new PaginatedResult<BoqListItemDto>(items, total, page, size, totalPages));
    }
}

using Jama.Application.Boqs.Contracts;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Boqs.Queries.GetContracts;

/// <summary>One approved quotation in the contract register: whether its contract has been made, who made it and
/// when, and who changed it last.</summary>
public sealed record ContractListItemDto(
    Guid BoqId,
    string BoqNumber,
    int RevisionNumber,
    string ProjectName,
    string? ClientName,
    string? SiteLocation,
    DateTime ApprovedAt,
    decimal GrandTotal,
    bool IsCreated,
    DateTime? CreatedAt,
    string? CreatedByName,
    DateTime? UpdatedAt,
    string? UpdatedByName,
    int ChangeCount);

/// <summary>The register, plus whether this account may create and edit contracts (everyone else only reads).</summary>
public sealed record ContractRegisterDto(IReadOnlyList<ContractListItemDto> Items, bool CanManage);

public sealed record ContractChangeDto(ContractChangeAction Action, string ByName, DateTime At);

/// <summary>One contract with its whole history, newest first.</summary>
public sealed record ContractDetailDto(ContractListItemDto Contract, IReadOnlyList<ContractChangeDto> History, bool CanManage);

/// <summary>
/// The contract register, open to every office account: every contract that has been CREATED (from the quotation's
/// "Create a Contract"), with who created it and who changed it. Approved quotations without a contract are not
/// listed — their contract is made from the quotation itself.
/// </summary>
public sealed record GetContractsQuery : IRequest<ApiResult<ContractRegisterDto>>;

public sealed record GetContractQuery(Guid BoqId) : IRequest<ApiResult<ContractDetailDto>>;

public sealed class GetContractsQueryHandler(IApplicationDbContext context, ICurrentUser actor)
    : IRequestHandler<GetContractsQuery, ApiResult<ContractRegisterDto>>,
      IRequestHandler<GetContractQuery, ApiResult<ContractDetailDto>>
{
    public async Task<ApiResult<ContractRegisterDto>> Handle(GetContractsQuery request, CancellationToken cancellationToken)
    {
        var items = await Rows(context.Boqs.AsNoTracking()
                .Where(b => b.Status == BoqStatus.Approved && b.ContractCreatedAt != null))
            .ToListAsync(cancellationToken);

        var ordered = items
            .OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt ?? x.ApprovedAt)
            .ToList();

        return ApiResult<ContractRegisterDto>.Success(new ContractRegisterDto(ordered, ContractTracking.CanManage(actor)));
    }

    public async Task<ApiResult<ContractDetailDto>> Handle(GetContractQuery request, CancellationToken cancellationToken)
    {
        var item = await Rows(context.Boqs.AsNoTracking()
                .Where(b => b.Id == request.BoqId && b.Status == BoqStatus.Approved))
            .FirstOrDefaultAsync(cancellationToken);
        if (item is null)
            return ApiResult<ContractDetailDto>.Failure("Contract not found.");

        var history = await context.ContractChanges.AsNoTracking()
            .Where(c => c.BoqId == request.BoqId)
            .OrderByDescending(c => c.CreatedAt)
            .Select(c => new ContractChangeDto(c.Action, c.ByName, c.CreatedAt))
            .ToListAsync(cancellationToken);

        return ApiResult<ContractDetailDto>.Success(new ContractDetailDto(item, history, ContractTracking.CanManage(actor)));
    }

    private IQueryable<ContractListItemDto> Rows(IQueryable<Domain.Entities.Boq> boqs) =>
        boqs.Select(b => new ContractListItemDto(
            b.Id,
            b.BoqNumber,
            b.RevisionNumber,
            b.ProjectName,
            b.ClientName,
            b.SiteLocation,
            b.ApprovedAt ?? b.CreatedAt,
            b.GrandTotal,
            b.ContractCreatedAt != null,
            b.ContractCreatedAt,
            b.ContractCreatedByName,
            b.ContractUpdatedAt,
            b.ContractUpdatedByName,
            context.ContractChanges.Count(c => c.BoqId == b.Id)));
}

using Jama.Application.Boqs.Contracts;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Boqs.Queries.GetBoqFlow;

public sealed record BoqFlowProformaDto(string Number, DateOnly IssuedOn, string IssuedByName);

public sealed record BoqFlowContractDto(DateTime CreatedAt, string? CreatedByName, DateTime? UpdatedAt, string? UpdatedByName);

/// <summary>
/// A quotation's document chain, drawn across the top of the quotation: the quotation itself, then whatever was made
/// from it — its proforma invoice and its contract — and what this account may do next.
/// </summary>
public sealed record BoqFlowDto(
    Guid BoqId,
    string BoqNumber,
    int RevisionNumber,
    BoqStatus Status,
    DateTime CreatedAt,
    DateTime? ApprovedAt,
    BoqFlowProformaDto? Proforma,
    /// <summary>Null until the contract is created.</summary>
    BoqFlowContractDto? Contract,
    /// <summary>Approved, no contract yet, and this account makes contracts.</summary>
    bool CanCreateContract,
    /// <summary>This account works in the administrator's proforma section.</summary>
    bool CanOpenProforma);

public sealed record GetBoqFlowQuery(Guid Id) : IRequest<ApiResult<BoqFlowDto>>;

public sealed class GetBoqFlowQueryHandler(IApplicationDbContext context, ICurrentUser actor)
    : IRequestHandler<GetBoqFlowQuery, ApiResult<BoqFlowDto>>
{
    public async Task<ApiResult<BoqFlowDto>> Handle(GetBoqFlowQuery request, CancellationToken cancellationToken)
    {
        var boq = await context.Boqs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
        if (boq is null || !BoqVisibility.CanSee(boq.Status, boq.PreparedById, actor))
            return ApiResult<BoqFlowDto>.Failure("BOQ not found.");

        var proforma = await context.ProformaInvoices.AsNoTracking()
            .Where(p => p.BoqId == boq.Id)
            .Select(p => new BoqFlowProformaDto(p.Number, p.IssuedOn, p.IssuedByName))
            .FirstOrDefaultAsync(cancellationToken);

        var contract = ContractTracking.IsCreated(boq)
            ? new BoqFlowContractDto(boq.ContractCreatedAt!.Value, boq.ContractCreatedByName, boq.ContractUpdatedAt, boq.ContractUpdatedByName)
            : null;

        return ApiResult<BoqFlowDto>.Success(new BoqFlowDto(
            boq.Id,
            boq.BoqNumber,
            boq.RevisionNumber,
            boq.Status,
            boq.CreatedAt,
            boq.ApprovedAt,
            proforma,
            contract,
            boq.Status == BoqStatus.Approved && contract is null && ContractTracking.CanManage(actor),
            actor.Role == Roles.Admin || actor.Has(Permissions.ProformaManage)));
    }
}

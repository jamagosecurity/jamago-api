using Jama.Application.Boqs.Contracts;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Boqs.Commands.CreateBoqContract;

/// <summary>
/// "Create contract" on an approved quotation. The contract's wording is fixed at that moment — the staff's own
/// text if the contract screen already had some, otherwise the default — and the creator is recorded. From then on
/// the contract shows as done in the register, and every office account can open it.
/// </summary>
public sealed record CreateBoqContractCommand(Guid Id) : IRequest<ApiResult<string>>;

public sealed class CreateBoqContractCommandHandler(
    IApplicationDbContext context,
    IContractTextTemplate textTemplate,
    ICurrentUser actor)
    : IRequestHandler<CreateBoqContractCommand, ApiResult<string>>
{
    public async Task<ApiResult<string>> Handle(CreateBoqContractCommand request, CancellationToken cancellationToken)
    {
        var boq = await context.Boqs.FirstOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
        if (boq is null || !BoqVisibility.CanSee(boq.Status, boq.PreparedById, actor))
            return ApiResult<string>.Failure("BOQ not found.");

        if (boq.Status != BoqStatus.Approved)
            return ApiResult<string>.Failure("A contract can only be created once this quotation is approved.");

        if (ContractTracking.IsCreated(boq))
            return ApiResult<string>.Failure("This contract has already been created.");

        boq.ContractText ??= textTemplate.BuildDefault(new ContractTextModel(
            boq.BoqNumber,
            boq.RevisionNumber,
            boq.ApprovedAt!.Value,
            boq.ProjectName,
            boq.SiteLocation,
            boq.ClientName,
            boq.GrandTotal));

        ContractTracking.Record(boq, actor, context, DateTime.UtcNow);
        await context.SaveChangesAsync(cancellationToken);

        return ApiResult<string>.Success(boq.Id.ToString());
    }
}

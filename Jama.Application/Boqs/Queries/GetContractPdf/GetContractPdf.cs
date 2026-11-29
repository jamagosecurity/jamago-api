using Jama.Application.Boqs.Contracts;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Boqs.Queries.GetContractPdf;

public sealed record ContractPdfDto(byte[] Content, string FileName);

/// <param name="PreviewText">For the contract screen's Preview: the wording on screen, printed as it stands without
/// saving anything. Null prints the saved contract (or the default).</param>
public sealed record GetContractPdfQuery(Guid Id, string? PreviewText = null) : IRequest<ApiResult<ContractPdfDto>>;

public sealed class GetContractPdfQueryHandler(
    IApplicationDbContext context,
    IContractPdfGenerator generator,
    IContractTextTemplate textTemplate,
    ICurrentUser actor)
    : IRequestHandler<GetContractPdfQuery, ApiResult<ContractPdfDto>>
{
    public async Task<ApiResult<ContractPdfDto>> Handle(
        GetContractPdfQuery request,
        CancellationToken cancellationToken)
    {
        var boq = await context.Boqs
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.Id, cancellationToken);

        if (boq is null || !BoqVisibility.CanSee(boq.Status, boq.PreparedById, actor))
            return ApiResult<ContractPdfDto>.Failure("BOQ not found.");

        // A contract represents an agreement, so it does not exist for a
        // quotation nobody has agreed to yet — unlike the plain PDF, there is
        // no watermarked "draft contract" to fall back to here.
        if (boq.Status != BoqStatus.Approved)
            return ApiResult<ContractPdfDto>.Failure(
                "A contract can only be generated once this quotation is approved.");

        // Once a contract has been created, every office account may open it (the contract register is open to
        // all). Before that, only the people who make contracts may preview the default wording.
        // A preview of unsaved wording is for the people who edit contracts.
        if (request.PreviewText is not null && !ContractTracking.CanManage(actor))
            return ApiResult<ContractPdfDto>.Failure("Only the people who make contracts can preview unsaved wording.");

        if (!ContractTracking.IsCreated(boq) && !ContractTracking.CanManage(actor))
            return ApiResult<ContractPdfDto>.Failure("This contract has not been created yet.");

        // Staff's own wording if the contract screen was ever saved for this
        // quotation, otherwise the same default that screen pre-fills with —
        // see GetDefaultContractTextQueryHandler, which builds it the
        // identical way so the two never drift apart.
        var preview = request.PreviewText?.Trim();
        var body = !string.IsNullOrEmpty(preview) ? preview : boq.ContractText ?? textTemplate.BuildDefault(new ContractTextModel(
            boq.BoqNumber,
            boq.RevisionNumber,
            boq.ApprovedAt!.Value,
            boq.ProjectName,
            boq.SiteLocation,
            boq.ClientName,
            boq.GrandTotal));

        var model = new ContractPdfModel(boq.BoqNumber, boq.RevisionNumber, boq.ApprovedAt!.Value, body)
        {
            // The contract no longer prints the BOQ (bill of quantities and prices): the agreement is the
            // wording, and the quotation itself is the priced document.
            ProjectName = boq.ProjectName ?? string.Empty,
        };

        return ApiResult<ContractPdfDto>.Success(
            new ContractPdfDto(
                generator.Generate(model),
                $"{boq.BoqNumber} Rev{boq.RevisionNumber} Contract.pdf"));
    }
}

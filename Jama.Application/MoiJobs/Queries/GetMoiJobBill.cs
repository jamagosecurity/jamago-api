using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Jobs;
using MediatR;
using Handlers = Jama.Application.Jobs.JobHandlers<Jama.Domain.Entities.MoiJob, Jama.Domain.Entities.MoiJobLine, Jama.Domain.Entities.MoiJobEvent, Jama.Domain.Entities.MoiJobPayment>;

namespace Jama.Application.MoiJobs.Queries;

/// <summary>The bill as a PDF, for staff who manage MOI jobs — a preview of what the client will get.</summary>
public sealed record GetMoiJobBillQuery(Guid Id) : IRequest<ApiResult<JobBillFileDto>>;

public sealed class GetMoiJobBillQueryHandler(IApplicationDbContext context, IJobBillPdfGenerator pdf)
    : Handlers.BillFile(MoiJobKind.Instance, context, pdf), IRequestHandler<GetMoiJobBillQuery, ApiResult<JobBillFileDto>>
{
    public Task<ApiResult<JobBillFileDto>> Handle(GetMoiJobBillQuery request, CancellationToken cancellationToken) =>
        ForStaffAsync(request.Id, cancellationToken);
}

/// <summary>The same bill for the client, found by the token in the link they were sent.</summary>
public sealed record GetMoiJobBillByTokenQuery(string Token) : IRequest<ApiResult<JobBillFileDto>>;

public sealed class GetMoiJobBillByTokenQueryHandler(IApplicationDbContext context, IJobBillPdfGenerator pdf)
    : Handlers.BillFile(MoiJobKind.Instance, context, pdf), IRequestHandler<GetMoiJobBillByTokenQuery, ApiResult<JobBillFileDto>>
{
    public Task<ApiResult<JobBillFileDto>> Handle(GetMoiJobBillByTokenQuery request, CancellationToken cancellationToken) =>
        ForClientAsync(request.Token, cancellationToken);
}

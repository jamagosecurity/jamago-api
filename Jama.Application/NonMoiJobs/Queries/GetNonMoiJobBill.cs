using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Jobs;
using MediatR;
using Handlers = Jama.Application.Jobs.JobHandlers<Jama.Domain.Entities.NonMoiJob, Jama.Domain.Entities.NonMoiJobLine, Jama.Domain.Entities.NonMoiJobEvent, Jama.Domain.Entities.NonMoiJobPayment>;

namespace Jama.Application.NonMoiJobs.Queries;

/// <summary>The bill as a PDF, for staff who manage Non-MOI jobs — a preview of what the client will get.</summary>
public sealed record GetNonMoiJobBillQuery(Guid Id) : IRequest<ApiResult<JobBillFileDto>>;

public sealed class GetNonMoiJobBillQueryHandler(IApplicationDbContext context, IJobBillPdfGenerator pdf)
    : Handlers.BillFile(NonMoiJobKind.Instance, context, pdf), IRequestHandler<GetNonMoiJobBillQuery, ApiResult<JobBillFileDto>>
{
    public Task<ApiResult<JobBillFileDto>> Handle(GetNonMoiJobBillQuery request, CancellationToken cancellationToken) =>
        ForStaffAsync(request.Id, cancellationToken);
}

/// <summary>The same bill for the client, found by the token in the link they were sent.</summary>
public sealed record GetNonMoiJobBillByTokenQuery(string Token) : IRequest<ApiResult<JobBillFileDto>>;

public sealed class GetNonMoiJobBillByTokenQueryHandler(IApplicationDbContext context, IJobBillPdfGenerator pdf)
    : Handlers.BillFile(NonMoiJobKind.Instance, context, pdf), IRequestHandler<GetNonMoiJobBillByTokenQuery, ApiResult<JobBillFileDto>>
{
    public Task<ApiResult<JobBillFileDto>> Handle(GetNonMoiJobBillByTokenQuery request, CancellationToken cancellationToken) =>
        ForClientAsync(request.Token, cancellationToken);
}

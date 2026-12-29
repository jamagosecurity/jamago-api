using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Jobs;
using MediatR;
using Handlers = Jama.Application.Jobs.JobHandlers<Jama.Domain.Entities.MoiJob, Jama.Domain.Entities.MoiJobLine, Jama.Domain.Entities.MoiJobEvent, Jama.Domain.Entities.MoiJobPayment>;

namespace Jama.Application.MoiJobs.Queries;

/// <summary>Every MOI job, newest first, for admin.</summary>
public sealed record GetMoiJobsQuery : IRequest<ApiResult<IReadOnlyList<JobDto>>>;

public sealed class GetMoiJobsQueryHandler(IApplicationDbContext context)
    : Handlers.GetAll(MoiJobKind.Instance, context), IRequestHandler<GetMoiJobsQuery, ApiResult<IReadOnlyList<JobDto>>>
{
    public Task<ApiResult<IReadOnlyList<JobDto>>> Handle(GetMoiJobsQuery request, CancellationToken cancellationToken) =>
        ListAsync(null, cancellationToken);
}

/// <summary>How many MOI jobs are waiting to be billed. Drives the red number beside MOI Jobs in the sidebar.</summary>
public sealed record GetJobsAwaitingCloseQuery : IRequest<ApiResult<int>>;

public sealed class GetJobsAwaitingCloseQueryHandler(IApplicationDbContext context)
    : Handlers.AwaitingClose(MoiJobKind.Instance, context), IRequestHandler<GetJobsAwaitingCloseQuery, ApiResult<int>>
{
    public Task<ApiResult<int>> Handle(GetJobsAwaitingCloseQuery request, CancellationToken cancellationToken) =>
        CountAsync(cancellationToken);
}

/// <summary>The signed-in technician's own MOI jobs — only those assigned to them.</summary>
public sealed record GetMyMoiJobsQuery : IRequest<ApiResult<IReadOnlyList<JobDto>>>;

public sealed class GetMyMoiJobsQueryHandler(IApplicationDbContext context, ICurrentUser actor)
    : Handlers.GetAll(MoiJobKind.Instance, context), IRequestHandler<GetMyMoiJobsQuery, ApiResult<IReadOnlyList<JobDto>>>
{
    public Task<ApiResult<IReadOnlyList<JobDto>>> Handle(GetMyMoiJobsQuery request, CancellationToken cancellationToken) =>
        ListAsync(actor.UserId, cancellationToken);
}

/// <summary>Who a MOI job can be issued to: technicians who may do MOI work.</summary>
public sealed record GetJobTechniciansQuery : IRequest<ApiResult<IReadOnlyList<JobTechnicianDto>>>;

public sealed class GetJobTechniciansQueryHandler(IApplicationDbContext context)
    : Handlers.Technicians(MoiJobKind.Instance, context), IRequestHandler<GetJobTechniciansQuery, ApiResult<IReadOnlyList<JobTechnicianDto>>>
{
    public Task<ApiResult<IReadOnlyList<JobTechnicianDto>>> Handle(GetJobTechniciansQuery request, CancellationToken cancellationToken) =>
        ListAsync(cancellationToken);
}

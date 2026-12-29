using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Jobs;
using MediatR;
using Handlers = Jama.Application.Jobs.JobHandlers<Jama.Domain.Entities.NonMoiJob, Jama.Domain.Entities.NonMoiJobLine, Jama.Domain.Entities.NonMoiJobEvent, Jama.Domain.Entities.NonMoiJobPayment>;

namespace Jama.Application.NonMoiJobs.Queries;

/// <summary>Every Non-MOI job, newest first, for admin.</summary>
public sealed record GetNonMoiJobsQuery : IRequest<ApiResult<IReadOnlyList<JobDto>>>;

public sealed class GetNonMoiJobsQueryHandler(IApplicationDbContext context)
    : Handlers.GetAll(NonMoiJobKind.Instance, context), IRequestHandler<GetNonMoiJobsQuery, ApiResult<IReadOnlyList<JobDto>>>
{
    public Task<ApiResult<IReadOnlyList<JobDto>>> Handle(GetNonMoiJobsQuery request, CancellationToken cancellationToken) =>
        ListAsync(null, cancellationToken);
}

/// <summary>How many Non-MOI jobs are waiting to be billed. Drives the red number beside Non-MOI Jobs in the sidebar.</summary>
public sealed record GetJobsAwaitingCloseQuery : IRequest<ApiResult<int>>;

public sealed class GetJobsAwaitingCloseQueryHandler(IApplicationDbContext context)
    : Handlers.AwaitingClose(NonMoiJobKind.Instance, context), IRequestHandler<GetJobsAwaitingCloseQuery, ApiResult<int>>
{
    public Task<ApiResult<int>> Handle(GetJobsAwaitingCloseQuery request, CancellationToken cancellationToken) =>
        CountAsync(cancellationToken);
}

/// <summary>The signed-in technician's own Non-MOI jobs — only those assigned to them.</summary>
public sealed record GetMyNonMoiJobsQuery : IRequest<ApiResult<IReadOnlyList<JobDto>>>;

public sealed class GetMyNonMoiJobsQueryHandler(IApplicationDbContext context, ICurrentUser actor)
    : Handlers.GetAll(NonMoiJobKind.Instance, context), IRequestHandler<GetMyNonMoiJobsQuery, ApiResult<IReadOnlyList<JobDto>>>
{
    public Task<ApiResult<IReadOnlyList<JobDto>>> Handle(GetMyNonMoiJobsQuery request, CancellationToken cancellationToken) =>
        ListAsync(actor.UserId, cancellationToken);
}

/// <summary>Who a Non-MOI job can be issued to: every technician.</summary>
public sealed record GetJobTechniciansQuery : IRequest<ApiResult<IReadOnlyList<JobTechnicianDto>>>;

public sealed class GetJobTechniciansQueryHandler(IApplicationDbContext context)
    : Handlers.Technicians(NonMoiJobKind.Instance, context), IRequestHandler<GetJobTechniciansQuery, ApiResult<IReadOnlyList<JobTechnicianDto>>>
{
    public Task<ApiResult<IReadOnlyList<JobTechnicianDto>>> Handle(GetJobTechniciansQuery request, CancellationToken cancellationToken) =>
        ListAsync(cancellationToken);
}

using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Jobs;
using MediatR;
using Handlers = Jama.Application.Jobs.JobHandlers<Jama.Domain.Entities.MoiJob, Jama.Domain.Entities.MoiJobLine, Jama.Domain.Entities.MoiJobEvent, Jama.Domain.Entities.MoiJobPayment>;

namespace Jama.Application.MoiJobs.Commands;

/// <summary>The technician finishes his own MOI job, priced from the MOI price list.</summary>
public sealed record CompleteMoiJobCommand(Guid Id, IReadOnlyList<CompleteJobLine>? Lines, string? Notes)
    : IRequest<ApiResult<JobDto>>, ICompleteJobRequest;

public sealed class CompleteMoiJobCommandValidator : CompleteJobValidator<CompleteMoiJobCommand>;

public sealed class CompleteMoiJobCommandHandler(IApplicationDbContext context, ICurrentUser actor)
    : Handlers.Complete(MoiJobKind.Instance, context, actor), IRequestHandler<CompleteMoiJobCommand, ApiResult<JobDto>>
{
    public Task<ApiResult<JobDto>> Handle(CompleteMoiJobCommand request, CancellationToken cancellationToken) =>
        CompleteAsync(request, cancellationToken);
}

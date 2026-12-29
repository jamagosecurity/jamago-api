using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Jobs;
using MediatR;
using Handlers = Jama.Application.Jobs.JobHandlers<Jama.Domain.Entities.NonMoiJob, Jama.Domain.Entities.NonMoiJobLine, Jama.Domain.Entities.NonMoiJobEvent, Jama.Domain.Entities.NonMoiJobPayment>;

namespace Jama.Application.NonMoiJobs.Commands;

/// <summary>The technician finishes his own Non-MOI job, priced from the Non-MOI price list.</summary>
public sealed record CompleteNonMoiJobCommand(Guid Id, IReadOnlyList<CompleteJobLine>? Lines, string? Notes)
    : IRequest<ApiResult<JobDto>>, ICompleteJobRequest;

public sealed class CompleteNonMoiJobCommandValidator : CompleteJobValidator<CompleteNonMoiJobCommand>;

public sealed class CompleteNonMoiJobCommandHandler(IApplicationDbContext context, ICurrentUser actor)
    : Handlers.Complete(NonMoiJobKind.Instance, context, actor), IRequestHandler<CompleteNonMoiJobCommand, ApiResult<JobDto>>
{
    public Task<ApiResult<JobDto>> Handle(CompleteNonMoiJobCommand request, CancellationToken cancellationToken) =>
        CompleteAsync(request, cancellationToken);
}

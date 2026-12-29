using FluentValidation;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Jobs;
using MediatR;
using Handlers = Jama.Application.Jobs.JobHandlers<Jama.Domain.Entities.NonMoiJob, Jama.Domain.Entities.NonMoiJobLine, Jama.Domain.Entities.NonMoiJobEvent, Jama.Domain.Entities.NonMoiJobPayment>;

namespace Jama.Application.NonMoiJobs.Commands;

/// <summary>Issues a Non-MOI job to a technician. Gated on nonmoijob.manage at the endpoint.</summary>
public sealed record CreateNonMoiJobCommand : JobRequest, IRequest<ApiResult<JobDto>>;

public sealed class CreateNonMoiJobCommandValidator : AbstractValidator<CreateNonMoiJobCommand>
{
    public CreateNonMoiJobCommandValidator() => JobRules.AddRulesTo(this);
}

public sealed class CreateNonMoiJobCommandHandler(IApplicationDbContext context, ICurrentUser actor)
    : Handlers.Create(NonMoiJobKind.Instance, context, actor), IRequestHandler<CreateNonMoiJobCommand, ApiResult<JobDto>>
{
    public Task<ApiResult<JobDto>> Handle(CreateNonMoiJobCommand request, CancellationToken cancellationToken) =>
        CreateAsync(request, cancellationToken);
}

public sealed record UpdateNonMoiJobCommand : JobRequest, IRequest<ApiResult<JobDto>>
{
    /// <summary>Set from the route by the endpoint.</summary>
    public Guid Id { get; init; }
}

public sealed class UpdateNonMoiJobCommandValidator : AbstractValidator<UpdateNonMoiJobCommand>
{
    public UpdateNonMoiJobCommandValidator() => JobRules.AddRulesTo(this);
}

public sealed class UpdateNonMoiJobCommandHandler(IApplicationDbContext context, TimeProvider timeProvider)
    : Handlers.Update(NonMoiJobKind.Instance, context, timeProvider), IRequestHandler<UpdateNonMoiJobCommand, ApiResult<JobDto>>
{
    public Task<ApiResult<JobDto>> Handle(UpdateNonMoiJobCommand request, CancellationToken cancellationToken) =>
        UpdateAsync(request.Id, request, cancellationToken);
}

public sealed record DeleteNonMoiJobCommand(Guid Id) : IRequest<ApiResult<string>>;

public sealed class DeleteNonMoiJobCommandHandler(IApplicationDbContext context)
    : Handlers.Delete(NonMoiJobKind.Instance, context), IRequestHandler<DeleteNonMoiJobCommand, ApiResult<string>>
{
    public Task<ApiResult<string>> Handle(DeleteNonMoiJobCommand request, CancellationToken cancellationToken) =>
        DeleteAsync(request.Id, cancellationToken);
}

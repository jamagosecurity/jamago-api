using FluentValidation;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Jobs;
using MediatR;
using Handlers = Jama.Application.Jobs.JobHandlers<Jama.Domain.Entities.MoiJob, Jama.Domain.Entities.MoiJobLine, Jama.Domain.Entities.MoiJobEvent, Jama.Domain.Entities.MoiJobPayment>;

namespace Jama.Application.MoiJobs.Commands;

/// <summary>Issues a MOI job to a technician. Gated on moijob.manage at the endpoint.</summary>
public sealed record CreateMoiJobCommand : JobRequest, IRequest<ApiResult<JobDto>>;

public sealed class CreateMoiJobCommandValidator : AbstractValidator<CreateMoiJobCommand>
{
    public CreateMoiJobCommandValidator() => JobRules.AddRulesTo(this);
}

public sealed class CreateMoiJobCommandHandler(IApplicationDbContext context, ICurrentUser actor)
    : Handlers.Create(MoiJobKind.Instance, context, actor), IRequestHandler<CreateMoiJobCommand, ApiResult<JobDto>>
{
    public Task<ApiResult<JobDto>> Handle(CreateMoiJobCommand request, CancellationToken cancellationToken) =>
        CreateAsync(request, cancellationToken);
}

public sealed record UpdateMoiJobCommand : JobRequest, IRequest<ApiResult<JobDto>>
{
    /// <summary>Set from the route by the endpoint.</summary>
    public Guid Id { get; init; }
}

public sealed class UpdateMoiJobCommandValidator : AbstractValidator<UpdateMoiJobCommand>
{
    public UpdateMoiJobCommandValidator() => JobRules.AddRulesTo(this);
}

public sealed class UpdateMoiJobCommandHandler(IApplicationDbContext context, TimeProvider timeProvider)
    : Handlers.Update(MoiJobKind.Instance, context, timeProvider), IRequestHandler<UpdateMoiJobCommand, ApiResult<JobDto>>
{
    public Task<ApiResult<JobDto>> Handle(UpdateMoiJobCommand request, CancellationToken cancellationToken) =>
        UpdateAsync(request.Id, request, cancellationToken);
}

public sealed record DeleteMoiJobCommand(Guid Id) : IRequest<ApiResult<string>>;

public sealed class DeleteMoiJobCommandHandler(IApplicationDbContext context)
    : Handlers.Delete(MoiJobKind.Instance, context), IRequestHandler<DeleteMoiJobCommand, ApiResult<string>>
{
    public Task<ApiResult<string>> Handle(DeleteMoiJobCommand request, CancellationToken cancellationToken) =>
        DeleteAsync(request.Id, cancellationToken);
}

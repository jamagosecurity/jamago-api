using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Domain.Entities;
using Jama.Domain.Enums;
using MediatR;

namespace Jama.Application.Boqs.Commands.CreateBoq;

public sealed record CreateBoqCommand : BoqFields, IRequest<ApiResult<BoqDto>>
{
    /// <summary>MOI (default), Non-MOI or Villa. Fixes the numbering and which inventory the lines come from.</summary>
    public BoqKind Kind { get; init; }
}

public sealed class CreateBoqCommandHandler(
    IApplicationDbContext context,
    ICurrentUser actor,
    TimeProvider timeProvider)
    : IRequestHandler<CreateBoqCommand, ApiResult<BoqDto>>
{
    public async Task<ApiResult<BoqDto>> Handle(
        CreateBoqCommand request,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;

        var boq = new Boq
        {
            Id = Guid.CreateVersion7(),
            Kind = request.Kind,
            BoqNumber = await BoqNumbers.NextAsync(context, request.Kind, cancellationToken),
            // Taken from the token, never the request: who prepared a bill is not
            // something the caller gets to assert.
            PreparedById = actor.UserId,
            PreparedByName = actor.DisplayName,
            CreatedAt = now,
            RevisionNumber = request.RevisionNumber ?? 0,
        };

        var (error, sections) = await BoqWriter.BuildAsync(
            boq, request, context, timeProvider, cancellationToken);

        if (error is not null)
            return ApiResult<BoqDto>.Failure(error);

        // Nothing is tracked yet, so the graph can be attached wholesale.
        foreach (var section in sections)
            boq.Sections.Add(section);

        context.Boqs.Add(boq);
        BoqWorkflow.Record(context, boq, BoqApprovalAction.Created, actor, now);

        await context.SaveChangesAsync(cancellationToken);

        return ApiResult<BoqDto>.Success(BoqMappings.ToDto(boq));
    }
}

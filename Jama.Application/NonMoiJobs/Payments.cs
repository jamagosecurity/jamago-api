using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Jobs;
using MediatR;
using Handlers = Jama.Application.Jobs.JobHandlers<Jama.Domain.Entities.NonMoiJob, Jama.Domain.Entities.NonMoiJobLine, Jama.Domain.Entities.NonMoiJobEvent, Jama.Domain.Entities.NonMoiJobPayment>;

namespace Jama.Application.NonMoiJobs;

/// <summary>Records money received for a Non-MOI job (see <see cref="AddJobPaymentRequest"/>).</summary>
public sealed record AddNonMoiJobPaymentCommand : AddJobPaymentRequest, IRequest<ApiResult<JobPaymentDto>>;

public sealed class AddNonMoiJobPaymentCommandHandler(
    IApplicationDbContext context, IFileStorage storage, ICurrentUser actor, TimeProvider clock)
    : Handlers.AddPayment(NonMoiJobKind.Instance, context, storage, actor, clock), IRequestHandler<AddNonMoiJobPaymentCommand, ApiResult<JobPaymentDto>>
{
    public Task<ApiResult<JobPaymentDto>> Handle(AddNonMoiJobPaymentCommand r, CancellationToken ct) => AddAsync(r, ct);
}

/// <summary>Removes a Non-MOI payment recorded by mistake. Super admin only, and it stays in the job's history.</summary>
public sealed record DeleteNonMoiJobPaymentCommand(Guid PaymentId) : IRequest<ApiResult<bool>>;

public sealed class DeleteNonMoiJobPaymentCommandHandler(
    IApplicationDbContext context, IFileStorage storage, ICurrentUser actor, TimeProvider clock)
    : Handlers.DeletePayment(NonMoiJobKind.Instance, context, storage, actor, clock), IRequestHandler<DeleteNonMoiJobPaymentCommand, ApiResult<bool>>
{
    public Task<ApiResult<bool>> Handle(DeleteNonMoiJobPaymentCommand r, CancellationToken ct) => DeleteAsync(r.PaymentId, ct);
}

/// <summary>The receipt file of an online Non-MOI payment.</summary>
public sealed record GetNonMoiJobPaymentReceiptQuery(Guid PaymentId) : IRequest<ApiResult<PaymentReceiptContent>>;

public sealed class GetNonMoiJobPaymentReceiptQueryHandler(IApplicationDbContext context, IFileStorage storage)
    : Handlers.PaymentReceipt(NonMoiJobKind.Instance, context, storage), IRequestHandler<GetNonMoiJobPaymentReceiptQuery, ApiResult<PaymentReceiptContent>>
{
    public Task<ApiResult<PaymentReceiptContent>> Handle(GetNonMoiJobPaymentReceiptQuery r, CancellationToken ct) => OpenAsync(r.PaymentId, ct);
}

/// <summary>Every Non-MOI payment received between two days (Doha dates, both included) with cash and online totals.</summary>
public sealed record GetCollectionsQuery(DateOnly? From, DateOnly? To) : IRequest<ApiResult<CollectionsDto>>;

public sealed class GetCollectionsQueryHandler(IApplicationDbContext context, TimeProvider clock)
    : Handlers.Collections(NonMoiJobKind.Instance, context, clock), IRequestHandler<GetCollectionsQuery, ApiResult<CollectionsDto>>
{
    public Task<ApiResult<CollectionsDto>> Handle(GetCollectionsQuery r, CancellationToken ct) => ListAsync(r.From, r.To, ct);
}

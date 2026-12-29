using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Jobs;
using MediatR;
using Handlers = Jama.Application.Jobs.JobHandlers<Jama.Domain.Entities.MoiJob, Jama.Domain.Entities.MoiJobLine, Jama.Domain.Entities.MoiJobEvent, Jama.Domain.Entities.MoiJobPayment>;

namespace Jama.Application.MoiJobs;

/// <summary>Records money received for a MOI job (see <see cref="AddJobPaymentRequest"/>).</summary>
public sealed record AddMoiJobPaymentCommand : AddJobPaymentRequest, IRequest<ApiResult<JobPaymentDto>>;

public sealed class AddMoiJobPaymentCommandHandler(
    IApplicationDbContext context, IFileStorage storage, ICurrentUser actor, TimeProvider clock)
    : Handlers.AddPayment(MoiJobKind.Instance, context, storage, actor, clock), IRequestHandler<AddMoiJobPaymentCommand, ApiResult<JobPaymentDto>>
{
    public Task<ApiResult<JobPaymentDto>> Handle(AddMoiJobPaymentCommand r, CancellationToken ct) => AddAsync(r, ct);
}

/// <summary>Removes a MOI payment recorded by mistake. Super admin only, and it stays in the job's history.</summary>
public sealed record DeleteMoiJobPaymentCommand(Guid PaymentId) : IRequest<ApiResult<bool>>;

public sealed class DeleteMoiJobPaymentCommandHandler(
    IApplicationDbContext context, IFileStorage storage, ICurrentUser actor, TimeProvider clock)
    : Handlers.DeletePayment(MoiJobKind.Instance, context, storage, actor, clock), IRequestHandler<DeleteMoiJobPaymentCommand, ApiResult<bool>>
{
    public Task<ApiResult<bool>> Handle(DeleteMoiJobPaymentCommand r, CancellationToken ct) => DeleteAsync(r.PaymentId, ct);
}

/// <summary>The receipt file of an online MOI payment.</summary>
public sealed record GetMoiJobPaymentReceiptQuery(Guid PaymentId) : IRequest<ApiResult<PaymentReceiptContent>>;

public sealed class GetMoiJobPaymentReceiptQueryHandler(IApplicationDbContext context, IFileStorage storage)
    : Handlers.PaymentReceipt(MoiJobKind.Instance, context, storage), IRequestHandler<GetMoiJobPaymentReceiptQuery, ApiResult<PaymentReceiptContent>>
{
    public Task<ApiResult<PaymentReceiptContent>> Handle(GetMoiJobPaymentReceiptQuery r, CancellationToken ct) => OpenAsync(r.PaymentId, ct);
}

/// <summary>Every MOI payment received between two days (Doha dates, both included) with cash and online totals.</summary>
public sealed record GetMoiCollectionsQuery(DateOnly? From, DateOnly? To) : IRequest<ApiResult<CollectionsDto>>;

public sealed class GetMoiCollectionsQueryHandler(IApplicationDbContext context, TimeProvider clock)
    : Handlers.Collections(MoiJobKind.Instance, context, clock), IRequestHandler<GetMoiCollectionsQuery, ApiResult<CollectionsDto>>
{
    public Task<ApiResult<CollectionsDto>> Handle(GetMoiCollectionsQuery r, CancellationToken ct) => ListAsync(r.From, r.To, ct);
}

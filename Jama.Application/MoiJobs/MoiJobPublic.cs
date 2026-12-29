using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Jobs;
using Jama.Application.Options;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Handlers = Jama.Application.Jobs.JobHandlers<Jama.Domain.Entities.MoiJob, Jama.Domain.Entities.MoiJobLine, Jama.Domain.Entities.MoiJobEvent, Jama.Domain.Entities.MoiJobPayment>;

namespace Jama.Application.MoiJobs;

/// <summary>The client's page for a MOI bill, found by the secret token in the link they were sent.</summary>
public sealed record GetPublicJobBillQuery(string Token) : IRequest<ApiResult<PublicJobBillDto>>;

public sealed class GetPublicJobBillQueryHandler(IApplicationDbContext context)
    : Handlers.PublicBill(MoiJobKind.Instance, context), IRequestHandler<GetPublicJobBillQuery, ApiResult<PublicJobBillDto>>
{
    public Task<ApiResult<PublicJobBillDto>> Handle(GetPublicJobBillQuery request, CancellationToken cancellationToken) =>
        PageAsync(request.Token, cancellationToken);
}

/// <summary>The client's answer to a MOI bill: approve, reject (with a reason) or comment.</summary>
public sealed record RespondToMoiJobCommand(string Token, string? Decision, string? Message, string? Name)
    : IRequest<ApiResult<PublicJobBillDto>>, IRespondToJobRequest;

public sealed class RespondToMoiJobCommandValidator : RespondToJobValidator<RespondToMoiJobCommand>;

public sealed class RespondToMoiJobCommandHandler(
    IApplicationDbContext context,
    IMailSender mail,
    IWhatsAppSender whatsApp,
    IBackgroundWork background,
    IOptions<MailSettings> mailOptions,
    IOptions<TwilioSettings> twilioOptions,
    TimeProvider timeProvider,
    ILogger<RespondToMoiJobCommandHandler> logger)
    : Handlers.Respond(MoiJobKind.Instance, context, mail, whatsApp, background, mailOptions, twilioOptions, timeProvider, logger),
      IRequestHandler<RespondToMoiJobCommand, ApiResult<PublicJobBillDto>>
{
    public Task<ApiResult<PublicJobBillDto>> Handle(RespondToMoiJobCommand request, CancellationToken cancellationToken) =>
        RespondAsync(request, cancellationToken);
}

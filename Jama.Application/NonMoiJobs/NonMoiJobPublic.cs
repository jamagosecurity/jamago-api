using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Jobs;
using Jama.Application.Options;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Handlers = Jama.Application.Jobs.JobHandlers<Jama.Domain.Entities.NonMoiJob, Jama.Domain.Entities.NonMoiJobLine, Jama.Domain.Entities.NonMoiJobEvent, Jama.Domain.Entities.NonMoiJobPayment>;

namespace Jama.Application.NonMoiJobs;

/// <summary>The client's page for a Non-MOI bill, found by the secret token in the link they were sent.</summary>
public sealed record GetPublicJobBillQuery(string Token) : IRequest<ApiResult<PublicJobBillDto>>;

public sealed class GetPublicJobBillQueryHandler(IApplicationDbContext context)
    : Handlers.PublicBill(NonMoiJobKind.Instance, context), IRequestHandler<GetPublicJobBillQuery, ApiResult<PublicJobBillDto>>
{
    public Task<ApiResult<PublicJobBillDto>> Handle(GetPublicJobBillQuery request, CancellationToken cancellationToken) =>
        PageAsync(request.Token, cancellationToken);
}

/// <summary>The client's answer to a Non-MOI bill: approve, reject (with a reason) or comment.</summary>
public sealed record RespondToNonMoiJobCommand(string Token, string? Decision, string? Message, string? Name)
    : IRequest<ApiResult<PublicJobBillDto>>, IRespondToJobRequest;

public sealed class RespondToNonMoiJobCommandValidator : RespondToJobValidator<RespondToNonMoiJobCommand>;

public sealed class RespondToNonMoiJobCommandHandler(
    IApplicationDbContext context,
    IMailSender mail,
    IWhatsAppSender whatsApp,
    IBackgroundWork background,
    IOptions<MailSettings> mailOptions,
    IOptions<TwilioSettings> twilioOptions,
    TimeProvider timeProvider,
    ILogger<RespondToNonMoiJobCommandHandler> logger)
    : Handlers.Respond(NonMoiJobKind.Instance, context, mail, whatsApp, background, mailOptions, twilioOptions, timeProvider, logger),
      IRequestHandler<RespondToNonMoiJobCommand, ApiResult<PublicJobBillDto>>
{
    public Task<ApiResult<PublicJobBillDto>> Handle(RespondToNonMoiJobCommand request, CancellationToken cancellationToken) =>
        RespondAsync(request, cancellationToken);
}

using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Jobs;
using Jama.Application.Options;
using MediatR;
using Microsoft.Extensions.Options;
using Handlers = Jama.Application.Jobs.JobHandlers<Jama.Domain.Entities.NonMoiJob, Jama.Domain.Entities.NonMoiJobLine, Jama.Domain.Entities.NonMoiJobEvent, Jama.Domain.Entities.NonMoiJobPayment>;

namespace Jama.Application.NonMoiJobs.Commands;

/// <summary>Sends a Non-MOI job's bill to the client for approval (see <see cref="ICloseJobRequest"/>).</summary>
public sealed record CloseNonMoiJobCommand(
    Guid Id,
    decimal Discount,
    string? Email,
    bool SendEmail,
    bool SendWhatsApp,
    string? MailboxKey) : IRequest<ApiResult<JobDto>>, ICloseJobRequest;

public sealed class CloseNonMoiJobCommandValidator : CloseJobValidator<CloseNonMoiJobCommand>;

public sealed class CloseNonMoiJobCommandHandler(
    IApplicationDbContext context,
    ICurrentUser actor,
    IMailSender mail,
    IWhatsAppSender whatsApp,
    IJobBillPdfGenerator billPdf,
    IOptions<MailSettings> mailOptions,
    IOptions<TwilioSettings> twilioOptions,
    TimeProvider timeProvider)
    : Handlers.Close(NonMoiJobKind.Instance, context, actor, mail, whatsApp, billPdf, mailOptions, twilioOptions, timeProvider),
      IRequestHandler<CloseNonMoiJobCommand, ApiResult<JobDto>>
{
    public Task<ApiResult<JobDto>> Handle(CloseNonMoiJobCommand request, CancellationToken cancellationToken) =>
        CloseAsync(request, cancellationToken);
}

using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Jobs;
using Jama.Application.Options;
using MediatR;
using Microsoft.Extensions.Options;
using Handlers = Jama.Application.Jobs.JobHandlers<Jama.Domain.Entities.MoiJob, Jama.Domain.Entities.MoiJobLine, Jama.Domain.Entities.MoiJobEvent, Jama.Domain.Entities.MoiJobPayment>;

namespace Jama.Application.MoiJobs.Commands;

/// <summary>Sends a MOI job's bill to the client for approval (see <see cref="ICloseJobRequest"/>).</summary>
public sealed record CloseMoiJobCommand(
    Guid Id,
    decimal Discount,
    string? Email,
    bool SendEmail,
    bool SendWhatsApp,
    string? MailboxKey) : IRequest<ApiResult<JobDto>>, ICloseJobRequest;

public sealed class CloseMoiJobCommandValidator : CloseJobValidator<CloseMoiJobCommand>;

public sealed class CloseMoiJobCommandHandler(
    IApplicationDbContext context,
    ICurrentUser actor,
    IMailSender mail,
    IWhatsAppSender whatsApp,
    IJobBillPdfGenerator billPdf,
    IOptions<MailSettings> mailOptions,
    IOptions<TwilioSettings> twilioOptions,
    TimeProvider timeProvider)
    : Handlers.Close(MoiJobKind.Instance, context, actor, mail, whatsApp, billPdf, mailOptions, twilioOptions, timeProvider),
      IRequestHandler<CloseMoiJobCommand, ApiResult<JobDto>>
{
    public Task<ApiResult<JobDto>> Handle(CloseMoiJobCommand request, CancellationToken cancellationToken) =>
        CloseAsync(request, cancellationToken);
}

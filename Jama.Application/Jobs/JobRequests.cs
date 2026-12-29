using FluentValidation;
using Jama.Application.Common.Models;
using Jama.Application.Options;
using MediatR;
using Microsoft.Extensions.Options;

namespace Jama.Application.Jobs;

public sealed record CompleteJobLine(string? Category, string? IssueType, int Quantity);

/// <summary>The technician finishes his own job: which issues he fixed and how many of each.
/// Prices are looked up from the job's price list — the technician never sends one.</summary>
public interface ICompleteJobRequest
{
    Guid Id { get; }
    IReadOnlyList<CompleteJobLine>? Lines { get; }
    string? Notes { get; }
}

public abstract class CompleteJobValidator<T> : AbstractValidator<T> where T : ICompleteJobRequest
{
    protected CompleteJobValidator()
    {
        RuleFor(x => x.Lines).NotNull().Must(l => l is { Count: > 0 }).WithMessage("Tick at least one issue you fixed.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.Category).NotEmpty();
            line.RuleFor(l => l.IssueType).NotEmpty();
            line.RuleFor(l => l.Quantity).InclusiveBetween(1, 99).WithMessage("Quantity must be between 1 and 99.");
        });
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}

/// <summary>
/// A manager (usually the person who issued the job) reviews what the technician did, may take a discount off the total
/// (nothing else about the prices can change), and SENDS THE BILL TO THE CLIENT for approval — by email, WhatsApp or both
/// (the person sending decides; many clients have no email), each carrying a link to the client's own page with
/// Approve / Reject / Comment. The job becomes "Sent" and locks while it is with the client.
/// If the client rejects or comments, it comes back ("ChangesRequested") and can be adjusted and sent again as the
/// next revision. The deal is Closed only when the client approves.
///
/// Sending is not all-or-nothing in one breath. Each channel that goes out is recorded at once, so if the second one
/// fails and the person tries again, only the one that has not gone out is sent — the client never gets the same email twice.
/// </summary>
public interface ICloseJobRequest
{
    Guid Id { get; }
    decimal Discount { get; }
    string? Email { get; }
    bool SendEmail { get; }
    bool SendWhatsApp { get; }
    string? MailboxKey { get; }
}

public abstract class CloseJobValidator<T> : AbstractValidator<T> where T : ICloseJobRequest
{
    public const decimal DiscountMax = 9_999_999.99m;

    protected CloseJobValidator()
    {
        RuleFor(x => x.Discount)
            .GreaterThanOrEqualTo(0m).WithMessage("The discount cannot be negative.")
            .LessThanOrEqualTo(DiscountMax).WithMessage($"The discount must be {DiscountMax:N2} or less.");
        // Email, WhatsApp or both — the person sending decides, but the bill has to go somewhere.
        RuleFor(x => x).Must(x => x.SendEmail || x.SendWhatsApp)
            .WithMessage("Choose how to send the bill: email, WhatsApp or both.")
            .OverridePropertyName("Channels");
        // Always: the bill email goes from it, and the team is told from it when the client answers.
        RuleFor(x => x.MailboxKey).NotEmpty().WithMessage("Choose which company mailbox to use.");
        RuleFor(x => x.Email)
            .Must(e => string.IsNullOrWhiteSpace(e) || Jama.Application.Mail.Commands.SendMailCommandValidator.IsAddress(e))
            .WithMessage("Enter a valid email address, like name@example.com.");
    }
}

/// <summary>The client's answer: approve, reject (with a reason) or comment (asking for a change).</summary>
public interface IRespondToJobRequest
{
    string Token { get; }
    string? Decision { get; }
    string? Message { get; }
    string? Name { get; }
}

public abstract class RespondToJobValidator<T> : AbstractValidator<T> where T : IRespondToJobRequest
{
    protected RespondToJobValidator()
    {
        RuleFor(x => x.Token).NotEmpty();
        RuleFor(x => x.Decision).Must(d => d is not null && new[] { "approve", "reject", "comment" }.Contains(d.Trim().ToLowerInvariant()))
            .WithMessage("Choose Approve, Reject or Comment.");
        RuleFor(x => x.Message).NotEmpty().WithMessage("Please write a few words, so we know what to change.")
            .MinimumLength(3).WithMessage("Please write a few words, so we know what to change.")
            .When(x => x.Decision is not null && x.Decision.Trim().ToLowerInvariant() is "reject" or "comment");
        RuleFor(x => x.Message).MaximumLength(1000).WithMessage("Please keep it under 1,000 characters.");
        RuleFor(x => x.Name).MaximumLength(100);
    }
}

/// <summary>
/// Money received for a job. Cash: the amount and who collected it. Online (bank transfer): the amount and the
/// transaction receipt, which is required. The day defaults to today (Doha) and may be any earlier day. A job can be
/// paid in parts; the total received can never be more than the bill.
/// </summary>
public abstract record AddJobPaymentRequest
{
    public Guid JobId { get; init; }
    public string Method { get; init; } = "Cash";
    public decimal Amount { get; init; }
    public DateOnly? ReceivedOn { get; init; }
    public Guid? CollectedById { get; init; }
    public string? Note { get; init; }
    public string? ReceiptFileName { get; init; }
    public string? ReceiptContentType { get; init; }
    public long ReceiptSize { get; init; }
    public Stream? Receipt { get; init; }
}

public sealed record PublicBillLineDto(string Issue, string Category, int Quantity, decimal UnitFee, decimal LineTotal);

/// <summary>What the client's page shows. Nothing internal: no staff names, no ids, no other jobs.</summary>
public sealed record PublicJobBillDto(
    string JobNumber,
    string CustomerName,
    string Location,
    int Revision,
    string Status,
    IReadOnlyList<PublicBillLineDto> Lines,
    decimal Total,
    decimal Discount,
    decimal AmountPayable,
    string PaymentAccountName,
    string PaymentCrNumber,
    string PaymentIban,
    /// <summary>True while the bill is waiting for the client's answer.</summary>
    bool CanRespond,
    /// <summary>"Approved", "Rejected" or "Commented" once the client has answered this revision.</summary>
    string? Decision,
    string? DecisionMessage,
    DateTime? DecidedAt,
    /// <summary>The client's own number, shown under "Billed to".</summary>
    string CustomerNumber = "",
    DateTime? CompletedAt = null,
    /// <summary>When this revision of the bill was sent: the invoice date.</summary>
    DateTime? IssuedAt = null);

/// <summary>A job's bill as a PDF file.</summary>
public sealed record JobBillFileDto(byte[] Content, string FileName);

public sealed record PaymentReceiptContent(Stream Content, string FileName, string ContentType);

public sealed record CollectionRowDto(
    Guid PaymentId, Guid JobId, string JobNumber, string CustomerName, string Method, decimal Amount, DateOnly ReceivedOn,
    string? CollectedByName, string TechnicianName, string? Note, bool HasReceipt, string RecordedByName, DateTime RecordedAt);

public sealed record CollectionsDto(DateOnly From, DateOnly To, decimal Cash, decimal Online, decimal Total, IReadOnlyList<CollectionRowDto> Rows);

public sealed record JobTechnicianDto(Guid AdminUserId, string FullName);

/// <summary>How a bill can be sent from this server: the company mailboxes (key and address only, never a password) and whether
/// WhatsApp is set up. Listed here rather than through the Company mail screen because the person sending a bill may not be
/// allowed to read the mailboxes — and so the page can offer only what will actually work, instead of letting someone tick
/// WhatsApp and be refused.</summary>
public sealed record GetBillMailboxesQuery : IRequest<ApiResult<BillSendOptionsDto>>;

public sealed record BillMailboxDto(string Key, string Address);

public sealed record BillSendOptionsDto(IReadOnlyList<BillMailboxDto> Mailboxes, bool WhatsAppAvailable);

public sealed class GetBillMailboxesQueryHandler(IOptions<MailSettings> options, IOptions<TwilioSettings> twilio)
    : IRequestHandler<GetBillMailboxesQuery, ApiResult<BillSendOptionsDto>>
{
    public Task<ApiResult<BillSendOptionsDto>> Handle(GetBillMailboxesQuery request, CancellationToken cancellationToken) =>
        Task.FromResult(ApiResult<BillSendOptionsDto>.Success(new BillSendOptionsDto(
            options.Value.Accounts.Where(a => a.IsConfigured).Select(a => new BillMailboxDto(a.Key, a.Address)).ToList(),
            twilio.Value.IsConfigured)));
}

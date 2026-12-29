using System.Globalization;
using System.Security.Cryptography;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Options;
using Jama.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jama.Application.Jobs;

public static partial class JobHandlers<TJob, TLine, TEvent, TPayment>
{
    /// <summary>Sends the bill to the client (see <see cref="ICloseJobRequest"/>). Anyone who reaches this handler holds
    /// the kind's manage permission (the endpoint requires it), so they may review and send the bill — not only the person
    /// who issued the job. A job is often issued by the administrator and billed by the staff member; the issuer is still
    /// told when the client answers.</summary>
    public abstract class Close(
        JobKind<TJob, TLine, TEvent, TPayment> kind,
        IApplicationDbContext context,
        ICurrentUser actor,
        IMailSender mail,
        IWhatsAppSender whatsApp,
        IJobBillPdfGenerator billPdf,
        IOptions<MailSettings> mailOptions,
        IOptions<TwilioSettings> twilioOptions,
        TimeProvider timeProvider) : Handler(kind, context)
    {
        protected async Task<ApiResult<JobDto>> CloseAsync(ICloseJobRequest request, CancellationToken cancellationToken)
        {
            var job = await Billed(Jobs).FirstOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
            if (job is null)
                return ApiResult<JobDto>.Failure("Job not found.");

            if (!request.SendEmail && !request.SendWhatsApp)
                return ApiResult<JobDto>.Failure("Choose how to send the bill: email, WhatsApp or both.");

            if (job.Status == "Closed")
                return ApiResult<JobDto>.Failure("The client has already approved this job.");
            if (job.Status == "Sent")
                return ApiResult<JobDto>.Failure("This bill is already with the client — waiting for their answer.");
            if (job.Status is not ("Completed" or "ChangesRequested"))
                return ApiResult<JobDto>.Failure("The technician has not completed this job yet.");
            if (request.Discount > job.WorkTotal)
                return ApiResult<JobDto>.Failure("The discount cannot be more than the total.");

            var email = JobRules.Clean(request.Email) ?? job.CustomerEmail;
            if (request.SendEmail && string.IsNullOrWhiteSpace(email))
                return ApiResult<JobDto>.Failure("Add the client's email address, or send the bill by WhatsApp only.");

            // The mailbox is needed either way: the bill email goes from it, and the team hears from it when the client answers.
            var account = mailOptions.Value.Accounts.FirstOrDefault(a =>
                string.Equals(a.Key, request.MailboxKey, StringComparison.OrdinalIgnoreCase));
            if (account is null || !account.IsConfigured)
                return ApiResult<JobDto>.Failure("That mailbox is not set up for sending.");

            string? whatsAppNumber = null;
            if (request.SendWhatsApp)
            {
                if (!twilioOptions.Value.IsConfigured)
                    return ApiResult<JobDto>.Failure("WhatsApp is not set up on this server yet. Send the bill by email.");
                whatsAppNumber = WhatsAppNumbers.ToE164(job.CustomerNumber);
                if (whatsAppNumber is null)
                    return ApiResult<JobDto>.Failure($"The customer number “{job.CustomerNumber}” is not a WhatsApp number. Edit the job to fix it, or send by email.");
            }

            // The client's earlier answer has been read: this send is a new revision of the bill. Done once — a retry after a
            // half-failed send finds ClientDecision already cleared and does not count a second revision.
            if (job.Status == "ChangesRequested" && job.ClientDecision is not null)
            {
                job.BillRevision += 1;
                job.ClientDecision = null;
                job.EmailSentAt = null;
                job.WhatsAppSentAt = null;
            }

            // What the client will see is fixed here, before anything goes out: the discount, the email address, and the
            // link token. If a send fails the person can retry and the bill will be exactly the same.
            job.Discount = request.Discount;
            job.AmountPayable = job.WorkTotal - request.Discount;
            job.CustomerEmail = email;
            job.SentFromAccount = account.Key;
            job.SentById = actor.UserId;
            job.BillToken ??= Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
            await Context.SaveChangesAsync(cancellationToken);

            var pageUrl = $"{mailOptions.Value.PublicSiteUrl.TrimEnd('/')}/{Kind.BillPagePath}/{job.BillToken}";

            if (request.SendEmail && job.EmailSentAt is null)
            {
                var failed = await SendEmailAsync(job, email!, account, pageUrl, cancellationToken);
                if (failed is not null) return ApiResult<JobDto>.Failure(failed);
            }

            if (request.SendWhatsApp && job.WhatsAppSentAt is null)
            {
                var message = JobBillWhatsApp.Bill(twilioOptions.Value, job.CustomerName, job.JobNumber, job.AmountPayable, pageUrl);
                var delivered = await whatsApp.SendAsync(whatsAppNumber!, message, cancellationToken);
                if (!delivered.Ok)
                {
                    var error = delivered.Error ?? "WhatsApp could not deliver the message.";
                    // An email that already went out stays recorded: trying again sends only the WhatsApp message.
                    return ApiResult<JobDto>.Failure(job.EmailSentAt is null
                        ? error
                        : $"The email was sent, but WhatsApp failed: {error} Try again to resend only the WhatsApp message, or turn WhatsApp off.");
                }

                job.WhatsAppSentAt = timeProvider.GetUtcNow().UtcDateTime;
                await Context.SaveChangesAsync(cancellationToken);
            }

            job.Status = "Sent";
            job.ClientMessage = null;
            job.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
            AddEvent(job.Id, "Sent", actor.DisplayName,
                string.Join(" + ", new[] { job.EmailSentAt is null ? null : "email", job.WhatsAppSentAt is null ? null : "WhatsApp" }
                    .Where(x => x is not null)),
                job.BillRevision, job.AmountPayable);
            await Context.SaveChangesAsync(cancellationToken);

            var saved = await Billed(Jobs.AsNoTracking()).FirstAsync(x => x.Id == job.Id, cancellationToken);
            return ApiResult<JobDto>.Success(ToDto(saved));
        }

        /// <summary>Emails the bill with its PDF and records it. Returns the error, or null once it has gone.</summary>
        private async Task<string?> SendEmailAsync(TJob job, string email, MailAccountSettings account, string pageUrl, CancellationToken cancellationToken)
        {
            var pdf = billPdf.Generate(BillModel(job));
            var card = await Jama.Application.Mail.EmailSignature.ResolveAsync(Context, account, cancellationToken);
            var (subject, text, html) = JobBillEmail.Bill(job, BillLines(job), pageUrl, account, timeProvider.GetUtcNow().UtcDateTime, card);

            var sent = await mail.SendAsync(
                new MailSendRequest(account.Key, "Jama Go", [email], [], subject, text, null,
                    [new MailAttachment(JobRules.BillFileName(job), "application/pdf", pdf)], html),
                cancellationToken);

            if (!sent.Ok)
                return sent.Error ?? "The email could not be sent.";

            job.EmailSentAt = timeProvider.GetUtcNow().UtcDateTime;
            Context.MailSendLogs.Add(new MailSendLog
            {
                Id = Guid.CreateVersion7(),
                AccountKey = account.Key,
                FromAddress = account.Address,
                ToAddresses = email,
                Subject = subject,
                SentById = actor.UserId,
                SentByName = actor.DisplayName,
                CopySavedToSent = sent.CopyUid is not null,
            });
            await Context.SaveChangesAsync(cancellationToken);
            return null;
        }
    }

    /// <summary>The bill as a PDF: for staff by the job's id (a preview of what the client will get), or for the client
    /// by the unguessable token in the link they were sent. Only a job that has actually been sent has a token, so a
    /// link cannot be guessed or forged.</summary>
    public abstract class BillFile(JobKind<TJob, TLine, TEvent, TPayment> kind, IApplicationDbContext context, IJobBillPdfGenerator pdf)
        : Handler(kind, context)
    {
        protected async Task<ApiResult<JobBillFileDto>> ForStaffAsync(Guid id, CancellationToken cancellationToken)
        {
            var job = await Jobs.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
            if (job is null) return ApiResult<JobBillFileDto>.Failure("Job not found.");
            if (job.Status == "Assigned") return ApiResult<JobBillFileDto>.Failure("There is no bill until the technician completes the job.");
            return ApiResult<JobBillFileDto>.Success(File(job));
        }

        protected async Task<ApiResult<JobBillFileDto>> ForClientAsync(string? token, CancellationToken cancellationToken)
        {
            var job = await SentJobAsync(Jobs, token, cancellationToken);
            return job is null ? ApiResult<JobBillFileDto>.Failure("Bill not found.") : ApiResult<JobBillFileDto>.Success(File(job));
        }

        private JobBillFileDto File(TJob job) => new(pdf.Generate(BillModel(job)), JobRules.BillFileName(job));
    }

    /// <summary>The sent job a client's link points to, or null for a link that is not valid.</summary>
    private static async Task<TJob?> SentJobAsync(IQueryable<TJob> jobs, string? token, CancellationToken cancellationToken)
    {
        token = token?.Trim();
        if (string.IsNullOrEmpty(token) || token.Length < 24) return null;
        var job = await jobs.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.BillToken == token, cancellationToken);
        return job is not null && JobRules.IsSent(job) ? job : null;
    }

    /// <summary>The client's page, found by the secret token in the link they were sent.</summary>
    public abstract class PublicBill(JobKind<TJob, TLine, TEvent, TPayment> kind, IApplicationDbContext context) : Handler(kind, context)
    {
        protected async Task<ApiResult<PublicJobBillDto>> PageAsync(string? token, CancellationToken cancellationToken)
        {
            var job = await SentJobAsync(Jobs, token, cancellationToken);
            if (job is null)
                return ApiResult<PublicJobBillDto>.Failure("This link is not valid.");

            var issuedAt = await Context.Set<TEvent>().AsNoTracking()
                .Where(e => e.JobId == job.Id && e.Action == "Sent" && e.Revision == job.BillRevision)
                .Select(e => (DateTime?)e.CreatedAt).MaxAsync(cancellationToken);

            return ApiResult<PublicJobBillDto>.Success(new PublicJobBillDto(
                job.JobNumber, job.CustomerName, job.Location, job.BillRevision, job.Status,
                BillLines(job).Select(l => new PublicBillLineDto(l.Issue, l.Category, l.Quantity, l.UnitFee, l.LineTotal)).ToList(),
                job.WorkTotal, job.Discount, job.AmountPayable,
                CompanyPaymentDetails.AccountName, CompanyPaymentDetails.CrNumber, CompanyPaymentDetails.Iban,
                job.Status == "Sent", job.ClientDecision, job.ClientMessage, job.ClientRespondedAt,
                job.CustomerNumber, job.CompletedAt, issuedAt ?? job.EmailSentAt ?? job.WhatsAppSentAt ?? job.UpdatedAt));
        }
    }

    /// <summary>The client's answer: approve, reject (with a reason) or comment (asking for a change).</summary>
    public abstract class Respond(
        JobKind<TJob, TLine, TEvent, TPayment> kind,
        IApplicationDbContext context,
        IMailSender mail,
        IWhatsAppSender whatsApp,
        IBackgroundWork background,
        IOptions<MailSettings> mailOptions,
        IOptions<TwilioSettings> twilioOptions,
        TimeProvider timeProvider,
        ILogger logger) : PublicBill(kind, context)
    {
        protected async Task<ApiResult<PublicJobBillDto>> RespondAsync(IRespondToJobRequest request, CancellationToken cancellationToken)
        {
            var token = request.Token.Trim();
            var job = token.Length < 24 ? null : await Jobs.Include(x => x.Lines)
                .FirstOrDefaultAsync(x => x.BillToken == token, cancellationToken);
            if (job is null || !JobRules.IsSent(job))
                return ApiResult<PublicJobBillDto>.Failure("This link is not valid.");

            // Only the bill that is actually waiting can be answered. A second tap, or a tap on an old email after the bill
            // was revised, is told so plainly instead of silently changing what was decided.
            if (job.Status == "Closed")
                return ApiResult<PublicJobBillDto>.Failure("You have already approved this bill. Thank you!");
            if (job.Status != "Sent")
                return ApiResult<PublicJobBillDto>.Failure("We have received your answer and are preparing an updated bill for you.");

            var decision = request.Decision!.Trim().ToLowerInvariant();
            var who = string.IsNullOrWhiteSpace(request.Name) ? job.CustomerName : request.Name.Trim();
            var message = JobRules.Clean(request.Message);
            var now = timeProvider.GetUtcNow().UtcDateTime;

            job.ClientResponderName = who;
            job.ClientRespondedAt = now;
            job.ClientMessage = message;
            job.UpdatedAt = now;

            string action;
            if (decision == "approve")
            {
                action = "Approved";
                job.ClientDecision = "Approved";
                job.Status = "Closed";            // the deal is final
                job.ClosedAt = now;
                job.ClosedByName = $"{who} (client)";
            }
            else
            {
                action = decision == "reject" ? "Rejected" : "Commented";
                job.ClientDecision = action;
                job.Status = "ChangesRequested";  // back to the person who issued it
            }

            AddEvent(job.Id, action, $"{who} (client)", message, job.BillRevision, job.AmountPayable);
            await Context.SaveChangesAsync(cancellationToken);

            // The answer is saved. Telling everyone takes several seconds of mail-server conversation, so it is handed to the
            // background: the client's page answers at once instead of hanging on our emails.
            var notes = await BuildNotificationsAsync(job, action, who, message, cancellationToken);

            // A bill that reached the client on WhatsApp is answered on WhatsApp too: a thank-you with the payment details,
            // or a receipt for their rejection or comment — the same as the emails.
            var clientWhatsApp = job.WhatsAppSentAt is not null && twilioOptions.Value.IsConfigured
                ? WhatsAppNumbers.ToE164(job.CustomerNumber) : null;
            var reply = clientWhatsApp is null ? null
                : action == "Approved" ? JobBillWhatsApp.Approved(twilioOptions.Value, job.CustomerName, job.JobNumber, job.AmountPayable)
                : JobBillWhatsApp.ReplyReceived(twilioOptions.Value, job.CustomerName, job.JobNumber, rejected: action == "Rejected");

            if (notes.Count > 0 || reply is not null)
                background.Enqueue(work => TellEveryoneAsync(job.JobNumber, notes, clientWhatsApp, reply, work));

            return await PageAsync(token, cancellationToken);
        }

        private async Task TellEveryoneAsync(string jobNumber, List<MailSendRequest> notes, string? clientWhatsApp, WhatsAppMessage? reply, CancellationToken token)
        {
            foreach (var note in notes)
            {
                try { await mail.SendAsync(note, token); }
                catch (Exception ex) { logger.LogWarning(ex, "Could not send a notification email for job {JobNumber}.", jobNumber); }
            }
            if (reply is null) return;
            try
            {
                var sent = await whatsApp.SendAsync(clientWhatsApp!, reply, token);
                if (!sent.Ok) logger.LogWarning("Could not WhatsApp the client about job {JobNumber}: {Error}", jobNumber, sent.Error);
            }
            catch (Exception ex) { logger.LogWarning(ex, "Could not WhatsApp the client about job {JobNumber}.", jobNumber); }
        }

        /// <summary>
        /// Who hears about the client's answer. Until the client approves, the bill is between the person who sent it and the
        /// client: a reject or comment goes to the sender (their login email and the mailbox the bill went from), and the
        /// client gets a receipt. An approval is final, so one email goes to everyone: the client, the company inbox
        /// (info@jamago.qa), the sender and the technician who did the work. Only built here (it needs the database); sent
        /// later, in the background, with best effort — the answer is already saved and staff see it in the app regardless.
        /// </summary>
        private async Task<List<MailSendRequest>> BuildNotificationsAsync(TJob job, string action, string who, string? message, CancellationToken ct)
        {
            var notes = new List<MailSendRequest>();
            try
            {
                var account = mailOptions.Value.Accounts.FirstOrDefault(a =>
                    string.Equals(a.Key, job.SentFromAccount, StringComparison.OrdinalIgnoreCase) && a.IsConfigured);
                if (account is null) return notes;

                var senderId = job.SentById ?? job.AssignedById;
                var emails = await Context.AdminUsers.AsNoTracking()
                    .Where(u => u.Id == senderId || u.Id == job.AssignedToId)
                    .Select(u => new { u.Id, u.Email }).ToListAsync(ct);
                var senderEmail = emails.FirstOrDefault(e => e.Id == senderId)?.Email;
                var technicianEmail = emails.FirstOrDefault(e => e.Id == job.AssignedToId)?.Email;
                var money = job.AmountPayable.ToString("N2", CultureInfo.InvariantCulture);

                if (action == "Approved")
                {
                    // ---- one email to everyone: the client, the company inbox, the sender and the technician
                    var heading = $"Invoice {job.JobNumber} approved";
                    var lines = new List<string>
                    {
                        $"Dear {job.CustomerName},",
                        $"Thank you for approving invoice {job.JobNumber} for QAR {money}.",
                        $"Approved by {who} on {(job.ClientRespondedAt ?? timeProvider.GetUtcNow().UtcDateTime).AddHours(3).ToString("d MMM yyyy, h:mm tt", CultureInfo.InvariantCulture)} (Doha time).",
                        "You can pay using the details below.",
                    };
                    var (text, html) = JobBillEmail.Note(heading, lines, CompanyPaymentDetails.AsText());
                    var to = Distinct(job.CustomerEmail);
                    var cc = Distinct(mailOptions.Value.CompanyInbox, senderEmail, technicianEmail)
                        .Where(a => !to.Contains(a, StringComparer.OrdinalIgnoreCase)).ToList();
                    if (to.Count == 0 && cc.Count > 0) { to = [cc[0]]; cc.RemoveAt(0); }
                    if (to.Count > 0)
                        notes.Add(new MailSendRequest(account.Key, "Jama Go", to, cc, $"{heading} — Jama Go Security Equipment", text, null, null, html));
                    return notes;
                }

                // ---- reject or comment: the sender only…
                var staffHeading = action == "Rejected"
                    ? $"{job.CustomerName} rejected invoice {job.JobNumber}"
                    : $"{job.CustomerName} commented on invoice {job.JobNumber}";
                var staffLines = new List<string>
                {
                    $"Invoice {job.JobNumber} · revision {job.BillRevision} · amount QAR {money}.",
                    $"Answered by {who} (the client).",
                };
                if (!string.IsNullOrWhiteSpace(message)) staffLines.Add($"Their message: “{message}”");
                staffLines.Add($"Open {Kind.Name} Jobs, adjust the discount if needed and send a new revision.");
                var (staffText, staffHtml) = JobBillEmail.Note(staffHeading, staffLines);
                var staffTo = Distinct(senderEmail, account.Address);
                if (staffTo.Count > 0)
                    notes.Add(new MailSendRequest(account.Key, "Jama Go", staffTo, [], staffHeading, staffText, null, null, staffHtml));

                // …and a receipt for the client
                if (!string.IsNullOrWhiteSpace(job.CustomerEmail))
                {
                    const string clientHeading = "We have received your message";
                    var clientLines = new List<string>
                    {
                        $"Dear {job.CustomerName},",
                        $"We have received your {(action == "Rejected" ? "rejection" : "comment")} on invoice {job.JobNumber}.",
                        "We will look at it and send you an updated invoice soon.",
                    };
                    var (clientText, clientHtml) = JobBillEmail.Note(clientHeading, clientLines);
                    notes.Add(new MailSendRequest(account.Key, "Jama Go", [job.CustomerEmail!], [], $"{clientHeading} — {job.JobNumber}", clientText, null, null, clientHtml));
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not prepare the notification emails for job {JobNumber}.", job.JobNumber);
            }

            return notes;
        }

        private static List<string> Distinct(params string?[] addresses) => addresses
            .Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}

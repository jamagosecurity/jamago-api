using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Jobs;

public static partial class JobHandlers<TJob, TLine, TEvent, TPayment>
{
    /// <summary>Records money received for a job (see <see cref="AddJobPaymentRequest"/>).</summary>
    public abstract class AddPayment(
        JobKind<TJob, TLine, TEvent, TPayment> kind, IApplicationDbContext context, IFileStorage storage, ICurrentUser actor, TimeProvider clock)
        : Handler(kind, context)
    {
        internal static readonly string[] ReceiptTypes = [".pdf", ".jpg", ".jpeg", ".png", ".webp", ".heic"];
        internal const long MaxReceiptBytes = 10 * 1024 * 1024;

        protected async Task<ApiResult<JobPaymentDto>> AddAsync(AddJobPaymentRequest r, CancellationToken ct)
        {
            static ApiResult<JobPaymentDto> Fail(string m) => ApiResult<JobPaymentDto>.Failure(m);

            var method = (r.Method ?? "").Trim();
            if (method.Equals("cash", StringComparison.OrdinalIgnoreCase)) method = "Cash";
            else if (method.Equals("online", StringComparison.OrdinalIgnoreCase)) method = "Online";
            else return Fail("Choose Cash or Online.");

            if (r.Amount <= 0) return Fail("Enter the amount received.");
            if (decimal.Round(r.Amount, 2) != r.Amount) return Fail("The amount can have at most 2 decimals.");

            var job = await Jobs.Include(x => x.Payments).FirstOrDefaultAsync(x => x.Id == r.JobId, ct);
            if (job is null) return Fail("Job not found.");
            if (job.Status == "Assigned") return Fail("The technician has not finished this job yet, so there is nothing to pay.");

            var due = JobRules.Payable(job) - job.Payments.Sum(p => p.Amount);
            if (due <= 0) return Fail("This job is already fully paid.");
            if (r.Amount > due) return Fail($"That is more than the balance. Only QAR {due:N2} is left to pay.");

            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime.AddHours(3));
            var day = r.ReceivedOn ?? today;
            if (day > today) return Fail("The date cannot be in the future.");
            if (day < today.AddYears(-1)) return Fail("The date is more than a year ago — check it.");

            var hasReceipt = r.Receipt is not null && r.ReceiptSize > 0;
            if (method == "Online" && !hasReceipt) return Fail("Upload the transaction receipt for an online payment.");

            string? collectedByName = null;
            if (r.CollectedById is { } who)
            {
                collectedByName = await Context.AdminUsers.AsNoTracking().Where(u => u.Id == who).Select(u => u.FullName).FirstOrDefaultAsync(ct);
                if (collectedByName is null) return Fail("That staff member was not found.");
            }

            var payment = new TPayment
            {
                Id = Guid.CreateVersion7(),
                JobId = job.Id,
                Method = method,
                Amount = r.Amount,
                ReceivedOn = day,
                CollectedById = method == "Cash" ? r.CollectedById : null,
                CollectedByName = method == "Cash" ? collectedByName : null,
                Note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim()[..Math.Min(r.Note.Trim().Length, 500)],
                RecordedById = actor.UserId,
                RecordedByName = actor.DisplayName ?? "Admin",
                CreatedAt = clock.GetUtcNow().UtcDateTime,
            };

            if (hasReceipt)
            {
                var failed = await SaveReceiptAsync(r, job.Id, payment, ct);
                if (failed is not null) return Fail(failed);
            }

            Context.Set<TPayment>().Add(payment);
            var paid = job.Payments.Sum(p => p.Amount) + payment.Amount;
            var how = method == "Cash"
                ? $"Cash QAR {payment.Amount:N2}" + (collectedByName is null ? " received at the office" : $" collected by {collectedByName}")
                : $"Online transfer QAR {payment.Amount:N2}";
            AddEvent(job.Id, "Payment", payment.RecordedByName,
                $"{how} on {day:d MMM yyyy}. Paid so far QAR {paid:N2} of QAR {JobRules.Payable(job):N2}.",
                job.BillRevision, payment.Amount, payment.CreatedAt);
            await Context.SaveChangesAsync(ct);
            return ApiResult<JobPaymentDto>.Success(JobRules.ToPaymentDto(payment));
        }

        /// <summary>Checks the receipt is the photo or PDF it claims to be and stores it. Returns the error, or null.</summary>
        private async Task<string?> SaveReceiptAsync(AddJobPaymentRequest r, Guid jobId, TPayment payment, CancellationToken ct)
        {
            var name = Path.GetFileName(r.ReceiptFileName ?? "receipt").Trim();
            var ext = Path.GetExtension(name).ToLowerInvariant();
            if (!ReceiptTypes.Contains(ext)) return "The receipt must be a photo (JPG, PNG, WEBP, HEIC) or a PDF.";
            if (r.ReceiptSize > MaxReceiptBytes) return "The receipt is too big. The limit is 10 MB.";

            var header = new byte[FileSignatures.HeaderLength];
            var read = 0;
            while (read < header.Length)
            {
                var n = await r.Receipt!.ReadAsync(header.AsMemory(read), ct);
                if (n == 0) break;
                read += n;
            }
            if (!FileSignatures.Matches(ext, header.AsSpan(0, read)))
                return "This file does not open as a photo or PDF. Check it and try again.";

            Stream content;
            if (r.Receipt!.CanSeek) { r.Receipt.Position = 0; content = r.Receipt; }
            else
            {
                // At most 10 MB, so holding it in memory to put the first bytes back is fine.
                var buffer = new MemoryStream();
                buffer.Write(header, 0, read);
                await r.Receipt.CopyToAsync(buffer, ct);
                buffer.Position = 0;
                content = buffer;
            }
            var key = string.Join('/', Kind.ReceiptFolder, jobId.ToString(), $"{payment.Id}{ext}");
            await storage.SaveAsync(content, key, ct);
            payment.ReceiptFileName = name;
            payment.ReceiptStorageKey = key;
            payment.ReceiptContentType = string.IsNullOrWhiteSpace(r.ReceiptContentType) ? "application/octet-stream" : r.ReceiptContentType;
            return null;
        }
    }

    /// <summary>Removes a payment recorded by mistake. Super admin only, and it stays in the job's history.</summary>
    public abstract class DeletePayment(
        JobKind<TJob, TLine, TEvent, TPayment> kind, IApplicationDbContext context, IFileStorage storage, ICurrentUser actor, TimeProvider clock)
        : Handler(kind, context)
    {
        protected async Task<ApiResult<bool>> DeleteAsync(Guid paymentId, CancellationToken ct)
        {
            if (!actor.IsSuperAdmin) return ApiResult<bool>.Failure("Only the super admin can remove a payment.");
            var p = await Context.Set<TPayment>().Include(x => x.Job).FirstOrDefaultAsync(x => x.Id == paymentId, ct);
            if (p is null) return ApiResult<bool>.Failure("Payment not found.");
            if (p.CashHandoverId is not null)
                return ApiResult<bool>.Failure("This cash was already handed over to the accountant, so it cannot be removed.");

            Context.Set<TPayment>().Remove(p);
            AddEvent(p.JobId, "PaymentRemoved", actor.DisplayName ?? "Super admin",
                $"{p.Method} QAR {p.Amount:N2} of {p.ReceivedOn:d MMM yyyy} removed.",
                p.Job.BillRevision, p.Amount, clock.GetUtcNow().UtcDateTime);
            await Context.SaveChangesAsync(ct);
            if (p.ReceiptStorageKey is not null) await storage.DeleteAsync(p.ReceiptStorageKey, ct);
            return ApiResult<bool>.Success(true);
        }
    }

    /// <summary>The receipt file of an online payment.</summary>
    public abstract class PaymentReceipt(JobKind<TJob, TLine, TEvent, TPayment> kind, IApplicationDbContext context, IFileStorage storage)
        : Handler(kind, context)
    {
        protected async Task<ApiResult<PaymentReceiptContent>> OpenAsync(Guid paymentId, CancellationToken ct)
        {
            var p = await Context.Set<TPayment>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == paymentId, ct);
            if (p?.ReceiptStorageKey is null) return ApiResult<PaymentReceiptContent>.Failure("No receipt for this payment.");
            var stream = await storage.OpenReadAsync(p.ReceiptStorageKey, ct);
            if (stream is null) return ApiResult<PaymentReceiptContent>.Failure("The receipt file is missing.");
            return ApiResult<PaymentReceiptContent>.Success(new(stream, p.ReceiptFileName ?? "receipt", p.ReceiptContentType ?? "application/octet-stream"));
        }
    }

    /// <summary>Every payment received between two days (Doha dates, both included) with cash and online totals.</summary>
    public abstract class Collections(JobKind<TJob, TLine, TEvent, TPayment> kind, IApplicationDbContext context, TimeProvider clock)
        : Handler(kind, context)
    {
        protected async Task<ApiResult<CollectionsDto>> ListAsync(DateOnly? fromDay, DateOnly? toDay, CancellationToken ct)
        {
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime.AddHours(3));
            var from = fromDay ?? today;
            var to = toDay ?? from;
            if (to < from) (from, to) = (to, from);
            if (to.DayNumber - from.DayNumber > 366) return ApiResult<CollectionsDto>.Failure("Pick at most one year.");

            var rows = await Context.Set<TPayment>().AsNoTracking()
                .Where(p => p.ReceivedOn >= from && p.ReceivedOn <= to)
                .OrderByDescending(p => p.ReceivedOn).ThenByDescending(p => p.CreatedAt)
                .Select(p => new CollectionRowDto(p.Id, p.JobId, p.Job.JobNumber, p.Job.CustomerName, p.Method,
                    p.Amount, p.ReceivedOn, p.CollectedByName, p.Job.AssignedToName, p.Note, p.ReceiptStorageKey != null,
                    p.RecordedByName, p.CreatedAt))
                .ToListAsync(ct);
            var cash = rows.Where(x => x.Method == "Cash").Sum(x => x.Amount);
            var online = rows.Where(x => x.Method == "Online").Sum(x => x.Amount);
            return ApiResult<CollectionsDto>.Success(new(from, to, cash, online, cash + online, rows));
        }
    }
}

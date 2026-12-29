using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Dia;
using Jama.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Jobs;

/// <summary>
/// The work of every job request, written once for all kinds of job. Each kind's MediatR handlers (MoiJobs, NonMoiJobs)
/// derive from these and only say which kind they are.
/// </summary>
public static partial class JobHandlers<TJob, TLine, TEvent, TPayment>
    where TJob : JobBase<TLine, TEvent, TPayment>, new()
    where TLine : JobLineBase<TJob>, new()
    where TEvent : JobEventBase<TJob>, new()
    where TPayment : JobPaymentBase<TJob>, new()
{
    /// <summary>The kind of job and its tables.</summary>
    public abstract class Handler(JobKind<TJob, TLine, TEvent, TPayment> kind, IApplicationDbContext context)
    {
        protected JobKind<TJob, TLine, TEvent, TPayment> Kind { get; } = kind;
        protected IApplicationDbContext Context { get; } = context;
        protected DbSet<TJob> Jobs => Context.Set<TJob>();

        protected JobDto ToDto(TJob job) => JobRules.ToDto(Kind, job);

        /// <summary>A job with its lines, bill history and payments.</summary>
        protected IQueryable<TJob> Billed(IQueryable<TJob> jobs) =>
            jobs.Include(x => x.Lines).Include(x => x.Events).Include(x => x.Payments);

        protected List<JobBillLine> BillLines(TJob job) => JobRules.BillLines(job.Lines, Kind.CategoryLabel);

        protected JobBillModel BillModel(TJob job) => JobRules.ToBillModel(job, BillLines(job));

        /// <summary>Adds one step to the job's bill history.</summary>
        protected void AddEvent(Guid jobId, string action, string actorName, string? note, int revision, decimal amount, DateTime? at = null)
        {
            var step = new TEvent
            {
                Id = Guid.CreateVersion7(),
                JobId = jobId,
                Action = action,
                ActorName = actorName,
                Note = note,
                Revision = revision,
                AmountPayable = amount,
            };
            if (at is not null) step.CreatedAt = at.Value;
            Context.Set<TEvent>().Add(step);
        }
    }

    /// <summary>Every job, newest first, for admin. Small enough to filter in the page.</summary>
    public abstract class GetAll(JobKind<TJob, TLine, TEvent, TPayment> kind, IApplicationDbContext context) : Handler(kind, context)
    {
        protected async Task<ApiResult<IReadOnlyList<JobDto>>> ListAsync(Guid? assignedTo, CancellationToken cancellationToken)
        {
            var jobs = Kind.WithDetails(Jobs.AsNoTracking());
            if (assignedTo is { } technician) jobs = jobs.Where(x => x.AssignedToId == technician);
            var list = await jobs.OrderByDescending(x => x.CreatedAt).ToListAsync(cancellationToken);
            return ApiResult<IReadOnlyList<JobDto>>.Success(list.Select(ToDto).ToList());
        }
    }

    /// <summary>How many finished jobs are waiting to be billed — finished and waiting for the issuer to send, or sent and
    /// the client asked for changes. Every manager can send a bill, so everyone sees the same number. Drives the red
    /// number beside the jobs page in the sidebar.</summary>
    public abstract class AwaitingClose(JobKind<TJob, TLine, TEvent, TPayment> kind, IApplicationDbContext context) : Handler(kind, context)
    {
        protected async Task<ApiResult<int>> CountAsync(CancellationToken cancellationToken) =>
            ApiResult<int>.Success(await Jobs.AsNoTracking()
                .CountAsync(x => x.Status == "Completed" || x.Status == "ChangesRequested", cancellationToken));
    }

    /// <summary>Who a job can be issued to — the picker's own list, queried here so a manager who is not an
    /// administrator can read it. Only technicians who will actually see the job in their portal can be picked.</summary>
    public abstract class Technicians(JobKind<TJob, TLine, TEvent, TPayment> kind, IApplicationDbContext context) : Handler(kind, context)
    {
        protected async Task<ApiResult<IReadOnlyList<JobTechnicianDto>>> ListAsync(CancellationToken cancellationToken)
        {
            var staff = await JobRules.Technicians(Context)
                .OrderBy(s => s.FullName)
                .Select(s => new { Id = s.AdminUserId!.Value, s.FullName, s.Account!.Role })
                .ToListAsync(cancellationToken);
            var permission = Kind.TechnicianPermission;
            if (permission is null)
                return ApiResult<IReadOnlyList<JobTechnicianDto>>.Success(staff.Select(s => new JobTechnicianDto(s.Id, s.FullName)).ToList());

            var ids = staff.Select(s => s.Id).ToList();
            var grants = await Context.UserPermissions.AsNoTracking().Where(p => ids.Contains(p.AdminUserId))
                .Select(p => new { p.AdminUserId, p.Permission }).ToListAsync(cancellationToken);
            var technicians = staff
                .Where(s => Jama.Application.Common.Permissions.EffectiveFor(s.Role, grants.Where(g => g.AdminUserId == s.Id).Select(g => g.Permission))
                    .Contains(permission))
                .Select(s => new JobTechnicianDto(s.Id, s.FullName))
                .ToList();
            return ApiResult<IReadOnlyList<JobTechnicianDto>>.Success(technicians);
        }
    }

    /// <summary>Issues a job to a technician. Who issued it is taken from the token: only this person (or an
    /// administrator) can close the deal.</summary>
    public abstract class Create(JobKind<TJob, TLine, TEvent, TPayment> kind, IApplicationDbContext context, ICurrentUser actor)
        : Handler(kind, context)
    {
        protected async Task<ApiResult<JobDto>> CreateAsync(IJobRequest request, CancellationToken cancellationToken)
        {
            var (technician, error) = await JobRules.FindTechnicianAsync(
                Context, request.AssignedToId, Kind.Name, Kind.TechnicianPermission, cancellationToken);
            if (technician is null)
                return ApiResult<JobDto>.Failure(error!);

            var job = new TJob
            {
                Id = Guid.CreateVersion7(),
                JobNumber = await JobRules.NextNumberAsync(Jobs, Kind.NumberPrefix, cancellationToken),
                AssignedToId = technician.AdminUserId!.Value,
                AssignedToName = technician.FullName,
                AssignedById = actor.UserId,
                AssignedByName = actor.DisplayName,
            };
            Fill(job, request);

            Jobs.Add(job);
            await Context.SaveChangesAsync(cancellationToken);
            return ApiResult<JobDto>.Success(ToDto(job));
        }
    }

    public abstract class Update(JobKind<TJob, TLine, TEvent, TPayment> kind, IApplicationDbContext context, TimeProvider timeProvider)
        : Handler(kind, context)
    {
        protected async Task<ApiResult<JobDto>> UpdateAsync(Guid id, IJobRequest request, CancellationToken cancellationToken)
        {
            var job = await Jobs.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
            if (job is null)
                return ApiResult<JobDto>.Failure("Job not found.");
            if (job.Status is "Sent" or "Closed")
                return ApiResult<JobDto>.Failure("This job's bill is with the client, so it cannot be changed.");

            // Re-checked only when the job is being handed to someone else, so a
            // technician who has since left does not block a typo fix.
            if (job.AssignedToId != request.AssignedToId)
            {
                var (technician, error) = await JobRules.FindTechnicianAsync(
                    Context, request.AssignedToId, Kind.Name, Kind.TechnicianPermission, cancellationToken);
                if (technician is null)
                    return ApiResult<JobDto>.Failure(error!);
                job.AssignedToId = technician.AdminUserId!.Value;
                job.AssignedToName = technician.FullName;
            }

            Fill(job, request);
            job.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;

            await Context.SaveChangesAsync(cancellationToken);
            return ApiResult<JobDto>.Success(ToDto(job));
        }
    }

    /// <summary>The fields typed on the job form.</summary>
    private static void Fill(TJob job, IJobRequest request)
    {
        job.CustomerName = request.CustomerName!.Trim();
        job.CustomerNumber = request.CustomerNumber!.Trim();
        job.Location = request.Location!.Trim();
        job.Latitude = SiteCoordinates.Round(request.Latitude);
        job.Longitude = SiteCoordinates.Round(request.Longitude);
        job.DescriptionEn = request.DescriptionEn!.Trim();
        job.DescriptionAr = JobRules.Clean(request.DescriptionAr);
        job.CustomerEmail = JobRules.Clean(request.CustomerEmail);
        job.ScheduledAt = request.ScheduledAt?.UtcDateTime;
    }

    public abstract class Delete(JobKind<TJob, TLine, TEvent, TPayment> kind, IApplicationDbContext context) : Handler(kind, context)
    {
        protected async Task<ApiResult<string>> DeleteAsync(Guid id, CancellationToken cancellationToken)
        {
            var job = await Jobs.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
            if (job is null)
                return ApiResult<string>.Failure("Job not found.");
            if (job.Status is "Sent" or "Closed")
                return ApiResult<string>.Failure("This job's bill has been sent to the client, so it cannot be removed.");

            Jobs.Remove(job);
            await Context.SaveChangesAsync(cancellationToken);
            return ApiResult<string>.Success("Job removed.");
        }
    }

    /// <summary>The technician finishes his own job: which issues he fixed and how many of each. Prices are looked up
    /// here from the kind's price list — the technician never sends one.</summary>
    public abstract class Complete(JobKind<TJob, TLine, TEvent, TPayment> kind, IApplicationDbContext context, ICurrentUser actor)
        : Handler(kind, context)
    {
        protected async Task<ApiResult<JobDto>> CompleteAsync(ICompleteJobRequest request, CancellationToken cancellationToken)
        {
            var job = await Jobs.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
            // Someone else's job looks exactly like a missing one.
            if (job is null || job.AssignedToId != actor.UserId)
                return ApiResult<JobDto>.Failure("Job not found.");
            if (job.Status != "Assigned")
                return ApiResult<JobDto>.Failure("This job is already completed.");

            var priceList = await Kind.PriceListAsync(Context, cancellationToken);

            var lines = new List<TLine>();
            var order = 0;
            foreach (var asked in request.Lines!)
            {
                var item = priceList.FirstOrDefault(c =>
                    string.Equals(c.Category, asked.Category!.Trim(), StringComparison.OrdinalIgnoreCase)
                    && string.Equals(c.Name, asked.IssueType!.Trim(), StringComparison.OrdinalIgnoreCase));
                if (item is null)
                    return ApiResult<JobDto>.Failure($"\"{asked.IssueType}\" is not on the price list any more. Refresh and try again.");

                lines.Add(new TLine
                {
                    Id = Guid.CreateVersion7(),
                    JobId = job.Id,
                    Category = item.Category,
                    IssueType = item.Name,
                    Quantity = asked.Quantity,
                    UnitFee = item.Price,
                    LineTotal = item.Price * asked.Quantity,
                    SortOrder = order++,
                });
            }

            Context.Set<TLine>().AddRange(lines);
            job.Status = "Completed";
            job.CompletedAt = DateTime.UtcNow;
            job.WorkTotal = lines.Sum(l => l.LineTotal);
            job.CompletionNotes = JobRules.Clean(request.Notes);
            await Context.SaveChangesAsync(cancellationToken);

            var saved = await Jobs.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.Id == job.Id, cancellationToken);
            return ApiResult<JobDto>.Success(ToDto(saved));
        }
    }
}

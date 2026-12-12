using System.Reflection;
using Jama.Application.Common.Interfaces;
using Jama.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Jama.Infrastructure.Data;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : DbContext(options), IApplicationDbContext
{
    public DbSet<AdminUser> AdminUsers => Set<AdminUser>();
    public DbSet<UserPermission> UserPermissions => Set<UserPermission>();
    public DbSet<ContactSubmission> ContactSubmissions => Set<ContactSubmission>();
    public DbSet<Staff> Staff => Set<Staff>();
    public DbSet<DiaInspection> DiaInspections => Set<DiaInspection>();
    public DbSet<DiaInspectionHistory> DiaInspectionHistory => Set<DiaInspectionHistory>();
    public DbSet<TechnicianInspection> TechnicianInspections => Set<TechnicianInspection>();
    public DbSet<TechnicianInspectionHistory> TechnicianInspectionHistory => Set<TechnicianInspectionHistory>();
    public DbSet<InspectionInvoice> InspectionInvoices => Set<InspectionInvoice>();
    public DbSet<VipClient> VipClients => Set<VipClient>();
    public DbSet<VipClientFolder> VipClientFolders => Set<VipClientFolder>();
    public DbSet<VipClientDocument> VipClientDocuments => Set<VipClientDocument>();
    public DbSet<Camera> Cameras => Set<Camera>();
    public DbSet<CameraImage> CameraImages => Set<CameraImage>();
    public DbSet<Quotation> Quotations => Set<Quotation>();
    public DbSet<QuotationLine> QuotationLines => Set<QuotationLine>();
    public DbSet<Boq> Boqs => Set<Boq>();
    public DbSet<BoqSection> BoqSections => Set<BoqSection>();
    public DbSet<BoqLine> BoqLines => Set<BoqLine>();
    public DbSet<BoqApprovalEvent> BoqApprovalEvents => Set<BoqApprovalEvent>();
    public DbSet<Drawing> Drawings => Set<Drawing>();
    public DbSet<DrawingFile> DrawingFiles => Set<DrawingFile>();
    public DbSet<DrawingApprovalEvent> DrawingApprovalEvents => Set<DrawingApprovalEvent>();
    public DbSet<ClientRegistration> ClientRegistrations => Set<ClientRegistration>();
    public DbSet<MaintenanceRequest> MaintenanceRequests => Set<MaintenanceRequest>();
    public DbSet<MaintenanceRequestLine> MaintenanceRequestLines => Set<MaintenanceRequestLine>();
    public DbSet<MaintenanceCatalogueItem> MaintenanceCatalogueItems => Set<MaintenanceCatalogueItem>();
    public DbSet<MaintenanceCatalogueImage> MaintenanceCatalogueImages => Set<MaintenanceCatalogueImage>();
    public DbSet<MaintenanceCatalogueChange> MaintenanceCatalogueChanges => Set<MaintenanceCatalogueChange>();
    public DbSet<ContractChange> ContractChanges => Set<ContractChange>();
    public DbSet<NonMoiJob> NonMoiJobs => Set<NonMoiJob>();
    public DbSet<NonMoiJobLine> NonMoiJobLines => Set<NonMoiJobLine>();
    public DbSet<NonMoiJobEvent> NonMoiJobEvents => Set<NonMoiJobEvent>();
    public DbSet<NonMoiJobPayment> NonMoiJobPayments => Set<NonMoiJobPayment>();
    public DbSet<MoiJob> MoiJobs => Set<MoiJob>();
    public DbSet<MoiJobLine> MoiJobLines => Set<MoiJobLine>();
    public DbSet<MoiJobEvent> MoiJobEvents => Set<MoiJobEvent>();
    public DbSet<MoiJobPayment> MoiJobPayments => Set<MoiJobPayment>();
    public DbSet<MoiJobDocument> MoiJobDocuments => Set<MoiJobDocument>();
    public DbSet<CashHandover> CashHandovers => Set<CashHandover>();
    public DbSet<TravelClaim> TravelClaims => Set<TravelClaim>();
    public DbSet<TravelClaimLine> TravelClaimLines => Set<TravelClaimLine>();
    public DbSet<TravelClaimPerson> TravelClaimPeople => Set<TravelClaimPerson>();
    public DbSet<TravelClaimEvent> TravelClaimEvents => Set<TravelClaimEvent>();
    public DbSet<Reimbursement> Reimbursements => Set<Reimbursement>();
    public DbSet<LunchRate> LunchRates => Set<LunchRate>();
    public DbSet<ProformaInvoice> ProformaInvoices => Set<ProformaInvoice>();
    public DbSet<ArchivedInvoice> ArchivedInvoices => Set<ArchivedInvoice>();
    public DbSet<ArchivedInvoiceLine> ArchivedInvoiceLines => Set<ArchivedInvoiceLine>();
    public DbSet<ArchivedQuotation> ArchivedQuotations => Set<ArchivedQuotation>();
    public DbSet<ArchivedQuotationLine> ArchivedQuotationLines => Set<ArchivedQuotationLine>();
    public DbSet<ArchivedQuotationEvent> ArchivedQuotationEvents => Set<ArchivedQuotationEvent>();
    public DbSet<MoiServiceItem> MoiServiceItems => Set<MoiServiceItem>();
    public DbSet<MoiServiceImage> MoiServiceImages => Set<MoiServiceImage>();
    public DbSet<MailMessage> MailMessages => Set<MailMessage>();
    public DbSet<MailAccountState> MailAccountStates => Set<MailAccountState>();
    public DbSet<MailSendLog> MailSendLogs => Set<MailSendLog>();

    /// <summary>Stand-in counters for databases without sequences (the in-memory one the tests use).</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> _localSequences = new();

    public async Task<long> NextSequenceValueAsync(string sequence, CancellationToken cancellationToken = default)
    {
        if (!DocumentSequences.All.Contains(sequence))
            throw new ArgumentOutOfRangeException(nameof(sequence), sequence, "Unknown document sequence.");
        if (!Database.IsRelational())
            return _localSequences.AddOrUpdate(sequence, 1, (_, value) => value + 1);
        // The name is one of the fixed constants above, never user input.
        return await Database.SqlQueryRaw<long>($"SELECT nextval('\"{sequence}\"') AS \"Value\"").SingleAsync(cancellationToken);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        // The audit trail is append-only so nobody can rewrite the record of what
        // happened to a DIA. Deleting the DIA itself is the one exception: its
        // history describes a record that no longer exists, and the foreign key
        // is Restrict, so the rows have to go with it. The exception is scoped to
        // exactly that — history may only be removed alongside its own parent, so
        // entries belonging to a surviving record stay untouchable.
        var deletedInspectionIds = ChangeTracker.Entries<DiaInspection>()
            .Where(x => x.State is EntityState.Deleted)
            .Select(x => x.Entity.Id)
            .ToHashSet();

        if (ChangeTracker.Entries<DiaInspectionHistory>()
            .Any(x => x.State is EntityState.Modified
                || (x.State is EntityState.Deleted
                    && !deletedInspectionIds.Contains(x.Entity.DiaInspectionId))))
        {
            throw new InvalidOperationException("DIA inspection audit records are immutable.");
        }

        if (ChangeTracker.Entries<TechnicianInspectionHistory>()
            .Any(x => x.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("Technician inspection audit records are immutable.");
        }

        return base.SaveChangesAsync(cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
        foreach (var sequence in DocumentSequences.All)
            builder.HasSequence<long>(sequence);

        // Every BaseEntity.Id is assigned in application code (Guid.CreateVersion7(),
        // or BaseEntity's own Guid.NewGuid() default) before it ever reaches the
        // context — the database never generates one. Left on the default
        // ValueGeneratedOnAdd convention, EF cannot tell "a new row I already
        // keyed myself" from "an existing row being re-attached" for an entity
        // that enters tracking by relationship fixup rather than an explicit
        // Add() — e.g. a new QuotationLine appended to an already-loaded
        // Quotation's Lines collection during an edit. It guessed the entity was
        // already in the database and issued an UPDATE instead of an INSERT,
        // which matched zero rows and threw a concurrency exception on every
        // edit of a document with line items. ValueGeneratedNever removes the
        // ambiguity: a set key always means Added when the entity is new.
        foreach (var entityType in builder.Model.GetEntityTypes())
        {
            if (typeof(BaseEntity).IsAssignableFrom(entityType.ClrType))
                builder.Entity(entityType.ClrType).Property(nameof(BaseEntity.Id)).ValueGeneratedNever();
        }
    }
}

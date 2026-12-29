using Jama.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Common.Interfaces;

public interface IApplicationDbContext
{
    DbSet<AdminUser> AdminUsers { get; }
    DbSet<UserPermission> UserPermissions { get; }
    DbSet<ContactSubmission> ContactSubmissions { get; }
    DbSet<Staff> Staff { get; }
    DbSet<DiaInspection> DiaInspections { get; }
    DbSet<DiaInspectionHistory> DiaInspectionHistory { get; }
    DbSet<TechnicianInspection> TechnicianInspections { get; }
    DbSet<TechnicianInspectionHistory> TechnicianInspectionHistory { get; }
    DbSet<InspectionInvoice> InspectionInvoices { get; }
    DbSet<VipClient> VipClients { get; }
    DbSet<VipClientFolder> VipClientFolders { get; }
    DbSet<VipClientDocument> VipClientDocuments { get; }
    DbSet<Camera> Cameras { get; }
    DbSet<CameraImage> CameraImages { get; }
    DbSet<Quotation> Quotations { get; }
    DbSet<QuotationLine> QuotationLines { get; }
    DbSet<Boq> Boqs { get; }
    DbSet<BoqSection> BoqSections { get; }
    DbSet<BoqLine> BoqLines { get; }
    DbSet<BoqApprovalEvent> BoqApprovalEvents { get; }
    DbSet<Drawing> Drawings { get; }
    DbSet<DrawingFile> DrawingFiles { get; }
    DbSet<DrawingApprovalEvent> DrawingApprovalEvents { get; }
    DbSet<ClientRegistration> ClientRegistrations { get; }
    DbSet<MaintenanceRequest> MaintenanceRequests { get; }
    DbSet<MaintenanceRequestLine> MaintenanceRequestLines { get; }
    DbSet<MaintenanceCatalogueItem> MaintenanceCatalogueItems { get; }
    DbSet<MaintenanceCatalogueImage> MaintenanceCatalogueImages { get; }
    DbSet<MaintenanceCatalogueChange> MaintenanceCatalogueChanges { get; }
    DbSet<ContractChange> ContractChanges { get; }
    DbSet<NonMoiJob> NonMoiJobs { get; }
    DbSet<NonMoiJobLine> NonMoiJobLines { get; }
    DbSet<NonMoiJobEvent> NonMoiJobEvents { get; }
    DbSet<NonMoiJobPayment> NonMoiJobPayments { get; }
    DbSet<MoiJob> MoiJobs { get; }
    DbSet<MoiJobLine> MoiJobLines { get; }
    DbSet<MoiJobEvent> MoiJobEvents { get; }
    DbSet<MoiJobPayment> MoiJobPayments { get; }
    DbSet<MoiJobDocument> MoiJobDocuments { get; }
    DbSet<SiteVisit> SiteVisits { get; }
    DbSet<SiteVisitArea> SiteVisitAreas { get; }
    DbSet<SiteVisitItem> SiteVisitItems { get; }
    DbSet<SiteVisitMedia> SiteVisitMedia { get; }
    DbSet<CashHandover> CashHandovers { get; }
    DbSet<TravelClaim> TravelClaims { get; }
    DbSet<TravelClaimLine> TravelClaimLines { get; }
    DbSet<TravelClaimPerson> TravelClaimPeople { get; }
    DbSet<TravelClaimEvent> TravelClaimEvents { get; }
    DbSet<Reimbursement> Reimbursements { get; }
    DbSet<LunchRate> LunchRates { get; }
    DbSet<ProformaInvoice> ProformaInvoices { get; }
    DbSet<MoiServiceItem> MoiServiceItems { get; }
    DbSet<MoiServiceImage> MoiServiceImages { get; }
    DbSet<MailMessage> MailMessages { get; }
    DbSet<MailAccountState> MailAccountStates { get; }
    DbSet<MailSendLog> MailSendLogs { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>The table of any entity, for code shared by several kinds of record (MOI and Non-MOI jobs).</summary>
    DbSet<TEntity> Set<TEntity>() where TEntity : class;

    /// <summary>The next value of a document-number sequence (see <see cref="DocumentSequences"/>). Each value is handed out
    /// once, even to two requests at the same moment, so two documents never get the same number.</summary>
    Task<long> NextSequenceValueAsync(string sequence, CancellationToken cancellationToken = default);
}

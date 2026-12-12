using Jama.Domain.Enums;

namespace Jama.Domain.Entities;

/// <summary>
/// A quotation from the system Jama Go used before (EyeOnTask), kept read-only for reference. Separate from our own
/// quotations (BOQs and <see cref="Quotation"/>): its number is not unique (the old system reused one) and it never
/// takes part in our numbering or approvals. Imported once from the EyeOnTask export; re-importing replaces it.
/// </summary>
public class ArchivedQuotation : BaseEntity
{
    public string Source { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;

    /// <summary>Running number, oldest quotation first.</summary>
    public int Sequence { get; set; }
    public string QuoteNumber { get; set; } = string.Empty;

    public DateOnly IssueDate { get; set; }
    public DateOnly? ValidUntil { get; set; }

    /// <summary>The old status in our terms (Sent, Accepted or Rejected); <see cref="SourceStatus"/> keeps the original.</summary>
    public QuotationStatus Status { get; set; } = QuotationStatus.Sent;
    public string? SourceStatus { get; set; }

    public string CustomerName { get; set; } = string.Empty;
    public string? ContactPerson { get; set; }
    public string? SiteLocation { get; set; }
    public string? CustomerPhone { get; set; }
    public string? CustomerPhone2 { get; set; }
    public string? CustomerEmail { get; set; }
    public string? CustomerAddress { get; set; }

    public decimal Subtotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal TotalBeforeDiscount { get; set; }
    public decimal SpecialDiscount { get; set; }
    public decimal GrandTotal { get; set; }
    public decimal AdvancePaid { get; set; }
    public decimal AdvancePercent { get; set; }

    public string? PoNumber { get; set; }
    public string? Description { get; set; }
    public string? Instruction { get; set; }
    public string? Notes { get; set; }
    public string? Terms { get; set; }
    public string? Comments { get; set; }
    public int AttachmentCount { get; set; }

    public string? PreparedByName { get; set; }
    public string? UpdatedByName { get; set; }
    public DateTime? SourceCreatedAt { get; set; }
    public DateTime? SourceUpdatedAt { get; set; }

    public ICollection<ArchivedQuotationLine> Lines { get; set; } = [];
    public ICollection<ArchivedQuotationEvent> History { get; set; } = [];
}

public class ArchivedQuotationLine : BaseEntity
{
    public Guid ArchivedQuotationId { get; set; }
    public ArchivedQuotation ArchivedQuotation { get; set; } = null!;

    public int SortOrder { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public string? ModelNo { get; set; }
    public string? Brand { get; set; }
    public string? Description { get; set; }
    public decimal Quantity { get; set; }
    public string? Unit { get; set; }
    public decimal UnitRate { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal LineTotal { get; set; }
    public bool IsOptional { get; set; }
    public decimal? SupplierCost { get; set; }
    public string? Picture { get; set; }
    public string? SourceItemId { get; set; }
}

/// <summary>One status change in the old system, as it recorded it.</summary>
public class ArchivedQuotationEvent : BaseEntity
{
    public Guid ArchivedQuotationId { get; set; }
    public ArchivedQuotation ArchivedQuotation { get; set; } = null!;

    public int SortOrder { get; set; }
    public DateTime? At { get; set; }
    public string? Status { get; set; }
    public string? ByName { get; set; }
    public string? Comment { get; set; }
}

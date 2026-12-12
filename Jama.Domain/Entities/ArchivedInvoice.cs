namespace Jama.Domain.Entities;

/// <summary>
/// An invoice from the system Jama Go used before (EyeOnTask), kept read-only for reference: what the client was
/// billed, what they paid and what is still due. Separate from our own documents — it never takes part in our
/// numbering, approvals or proforma invoices. Imported once from the EyeOnTask export; re-importing replaces it.
/// </summary>
public class ArchivedInvoice : BaseEntity
{
    /// <summary>Where it came from, e.g. "EyeOnTask". With <see cref="SourceId"/> it is unique.</summary>
    public string Source { get; set; } = string.Empty;
    /// <summary>The record's id in the old system.</summary>
    public string SourceId { get; set; } = string.Empty;

    /// <summary>Running number, oldest invoice first.</summary>
    public int Sequence { get; set; }
    /// <summary>The invoice number the client received, e.g. "INVJM-679".</summary>
    public string Number { get; set; } = string.Empty;

    public DateOnly InvoiceDate { get; set; }
    public DateOnly? DueDate { get; set; }

    public string ClientName { get; set; } = string.Empty;
    public string? ContactPerson { get; set; }
    public string? ContactNumber { get; set; }
    public string? Email { get; set; }
    public string? Location { get; set; }
    public string? BillTo { get; set; }

    public string? QuoteNumber { get; set; }
    public string? PoNumber { get; set; }

    public decimal Subtotal { get; set; }
    public decimal Discount { get; set; }
    public decimal Tax { get; set; }
    /// <summary>Where the old system's total differs from the lines (rounding, or a total with no lines).</summary>
    public decimal RoundOff { get; set; }
    public decimal NetTotal { get; set; }
    public decimal Paid { get; set; }
    public decimal BalanceDue { get; set; }
    /// <summary>"Paid", "Partially paid", "Unpaid" or "No amount", as the old system had it.</summary>
    public string PaymentStatus { get; set; } = string.Empty;

    public string? Notes { get; set; }
    public string? Contract { get; set; }
    public string? IssuedByName { get; set; }
    public string? UpdatedByName { get; set; }
    public DateTime? SourceCreatedAt { get; set; }
    public DateTime? SourceUpdatedAt { get; set; }
    public DateTime? MailSentAt { get; set; }
    public string? SourceTypeCode { get; set; }

    public ICollection<ArchivedInvoiceLine> Lines { get; set; } = [];
}

public class ArchivedInvoiceLine : BaseEntity
{
    public Guid ArchivedInvoiceId { get; set; }
    public ArchivedInvoice ArchivedInvoice { get; set; } = null!;

    public int Number { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? ItemName { get; set; }
    public string? Brand { get; set; }
    public string? Model { get; set; }
    public string? Unit { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal Total { get; set; }
    public decimal? SupplierCost { get; set; }
    /// <summary>File name of the item's picture in the export's "Item Pictures" folder.</summary>
    public string? Picture { get; set; }
    public string? SourceItemId { get; set; }
}

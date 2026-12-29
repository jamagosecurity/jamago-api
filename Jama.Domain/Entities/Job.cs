namespace Jama.Domain.Entities;

/// <summary>
/// A job admin hands to one technician: who the customer is, where the site is (with an optional map pin), and what
/// needs doing in English and Arabic. MOI and Non-MOI jobs are the same work order with the same bill life, each in
/// its own tables; this holds everything they share.
///
/// Separate from MaintenanceRequest on purpose: a ticket is a priced checklist a client or technician files; this is a
/// work order admin issues.
/// </summary>
public abstract class JobBase : BaseEntity
{
    /// <summary>Human reference, e.g. "MOJ-00007" or "NMJ-00007". Unique.</summary>
    public string JobNumber { get; set; } = string.Empty;

    public string CustomerName { get; set; } = string.Empty;
    public string CustomerNumber { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;

    /// <summary>Optional site pin; both or neither — the same rule as a DIA site.</summary>
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    public string DescriptionEn { get; set; } = string.Empty;
    public string? DescriptionAr { get; set; }

    /// <summary>When the technician is to visit the site, set by whoever issues the job. UTC; shown in Doha time.</summary>
    public DateTime? ScheduledAt { get; set; }

    /// <summary>The technician (an AdminUser id) who sees this job.</summary>
    public Guid AssignedToId { get; set; }
    public string AssignedToName { get; set; } = string.Empty;

    /// <summary>The client's email, so the bill can be sent when the deal is closed. Optional: it can also be typed at that point.</summary>
    public string? CustomerEmail { get; set; }

    /// <summary>Who issued the job. Only this person (and administrators) can close the deal.
    /// Empty for jobs issued before this was recorded — those can be closed by an administrator only.</summary>
    public Guid AssignedById { get; set; }
    public string AssignedByName { get; set; } = string.Empty;

    /// <summary>Where the job is: "Assigned" (with the technician) → "Completed" (he has finished; waiting for the issuer)
    /// → "Sent" (the bill is with the client for approval) → "Closed" (the client approved — final), or
    /// "ChangesRequested" (the client rejected or commented; back to the issuer to adjust and send again).</summary>
    public string Status { get; set; } = "Assigned";
    public DateTime? CompletedAt { get; set; }

    /// <summary>Sum of the work lines, from the price list at the moment of completion.</summary>
    public decimal WorkTotal { get; set; }
    public string? CompletionNotes { get; set; }

    // ===== Closing the deal =====

    /// <summary>A lump sum off <see cref="WorkTotal"/>, in QAR. Never more than the total. Prices and items are never editable.</summary>
    public decimal Discount { get; set; }

    /// <summary>What the client pays: <see cref="WorkTotal"/> less <see cref="Discount"/>. Set when the deal is closed.</summary>
    public decimal AmountPayable { get; set; }

    public DateTime? ClosedAt { get; set; }
    public Guid? ClosedById { get; set; }
    public string? ClosedByName { get; set; }

    /// <summary>When the bill email / WhatsApp message went out. Kept separately so a retry after one failed
    /// never sends the channel that already worked a second time.</summary>
    public DateTime? EmailSentAt { get; set; }
    public DateTime? WhatsAppSentAt { get; set; }
    public string? SentFromAccount { get; set; }
    /// <summary>The staff member who last sent the bill: they are told when the client answers.</summary>
    public Guid? SentById { get; set; }

    /// <summary>An unguessable token that makes the bill's PDF link work for the client without signing in.</summary>
    public string? BillToken { get; set; }

    /// <summary>Which version of the bill the client is looking at. Starts at 1; sending again after the client asked for
    /// changes makes it 2, 3, and so on. Shown on the bill and the client's page once it is above 1.</summary>
    public int BillRevision { get; set; } = 1;

    // ===== What the client answered =====

    /// <summary>"Approved", "Rejected" or "Commented" — the client's latest answer on the current revision.</summary>
    public string? ClientDecision { get; set; }
    public string? ClientMessage { get; set; }
    public string? ClientResponderName { get; set; }
    public DateTime? ClientRespondedAt { get; set; }
}

/// <summary>A job with its own kinds of line, event and payment.</summary>
public abstract class JobBase<TLine, TEvent, TPayment> : JobBase
{
    /// <summary>Every step of the bill's life — sent, approved, rejected, commented, sent again — oldest first.</summary>
    public ICollection<TEvent> Events { get; set; } = [];

    public ICollection<TLine> Lines { get; set; } = [];

    /// <summary>Money received for this job — cash a technician collected, or an online transfer with its receipt.</summary>
    public ICollection<TPayment> Payments { get; set; } = [];
}

/// <summary>A row that belongs to one job. The column keeps its table's own name (MoiJobId, NonMoiJobId).</summary>
public abstract class JobChild<TJob> : BaseEntity where TJob : JobBase
{
    public Guid JobId { get; set; }
    public TJob Job { get; set; } = null!;
}

/// <summary>One issue the technician fixed on a job, priced from the catalogue when he completed it.
/// Prices are copied, so a later change to the price list never rewrites a finished job.</summary>
public abstract class JobLineBase<TJob> : JobChild<TJob> where TJob : JobBase
{
    public string Category { get; set; } = string.Empty;
    public string IssueType { get; set; } = string.Empty;
    public int Quantity { get; set; } = 1;
    public decimal UnitFee { get; set; }
    public decimal LineTotal { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>One step in a job's bill history. Append-only: nothing here is ever edited.</summary>
public abstract class JobEventBase<TJob> : JobChild<TJob> where TJob : JobBase
{
    /// <summary>"Sent", "Approved", "Rejected" or "Commented".</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>Who did it: a staff member's name, or the client's.</summary>
    public string ActorName { get; set; } = string.Empty;

    public string? Note { get; set; }
    public int Revision { get; set; } = 1;
    public decimal AmountPayable { get; set; }
}

/// <summary>
/// One payment received for a job. Cash: who collected it (usually the technician). Online: a bank transfer,
/// always with its receipt (photo or PDF) as proof. Recorded by the job's admin; only the super admin can remove one.
/// </summary>
public abstract class JobPaymentBase<TJob> : JobChild<TJob> where TJob : JobBase
{
    /// <summary>"Cash" or "Online".</summary>
    public string Method { get; set; } = "Cash";
    public decimal Amount { get; set; }

    /// <summary>The day the money came in (Doha date).</summary>
    public DateOnly ReceivedOn { get; set; }

    /// <summary>Who took the cash — a technician or another staff member. Empty means the office.</summary>
    public Guid? CollectedById { get; set; }
    public string? CollectedByName { get; set; }

    /// <summary>Set once the accountant has received this cash. Cash with a handover cannot be removed.</summary>
    public Guid? CashHandoverId { get; set; }

    public string? Note { get; set; }

    public string? ReceiptFileName { get; set; }
    public string? ReceiptStorageKey { get; set; }
    public string? ReceiptContentType { get; set; }

    public Guid RecordedById { get; set; }
    public string RecordedByName { get; set; } = string.Empty;
}

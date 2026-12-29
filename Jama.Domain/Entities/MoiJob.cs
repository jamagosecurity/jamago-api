namespace Jama.Domain.Entities;

/// <summary>
/// A MOI job admin hands to one technician (see <see cref="JobBase"/>). The MOI counterpart of an activated DIA
/// record — the technician sees it with a Navigate button — except that it goes to the one technician it is assigned
/// to rather than to all of them.
/// </summary>
public class MoiJob : JobBase<MoiJobLine, MoiJobEvent, MoiJobPayment>
{
    /// <summary>Files the MOI admin attaches for the technician — CCTV drawing, BOQ, storage calculation — so he opens
    /// them on his phone at the site instead of collecting them from the office.</summary>
    public ICollection<MoiJobDocument> Documents { get; set; } = [];
}

/// <summary>One file attached to a MOI job for the technician: a drawing, a BOQ, a storage calculation or another file.</summary>
public class MoiJobDocument : BaseEntity
{
    public Guid MoiJobId { get; set; }
    public MoiJob MoiJob { get; set; } = null!;

    /// <summary>"Drawing", "Boq", "Storage" or "Other".</summary>
    public string Kind { get; set; } = "Other";

    public string FileName { get; set; } = string.Empty;
    public string StorageKey { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    /// <summary>The original size in bytes, before compression.</summary>
    public long Size { get; set; }

    /// <summary>True when the stored copy is gzip-compressed (it is decompressed again when downloaded).
    /// False when compressing would not save space — then the file is stored as it came.</summary>
    public bool Compressed { get; set; }

    public Guid UploadedById { get; set; }
    public string UploadedByName { get; set; } = string.Empty;
}

/// <summary>One issue fixed on a MOI job, priced from the MOI price list.</summary>
public class MoiJobLine : JobLineBase<MoiJob>;

/// <summary>One step in a MOI job's bill history.</summary>
public class MoiJobEvent : JobEventBase<MoiJob>;

/// <summary>One payment received for a MOI job, recorded by the MOI admin.</summary>
public class MoiJobPayment : JobPaymentBase<MoiJob>;

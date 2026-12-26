namespace Jama.Domain.Entities;

/// <summary>
/// A CCTV survey of a customer's site, filled in by the technician on his phone while he walks the building: the
/// customer and location, every existing camera floor by floor with its photo, the installed NVR/rack/UPS/switch, the
/// materials already on site, and what the DIA will need. Internal: the office prints it as the Site Visit Report.
/// </summary>
public class SiteVisit : BaseEntity
{
    /// <summary>SV-JG-00001.</summary>
    public string Number { get; set; } = string.Empty;

    /// <summary>"Draft" while the technician is filling it in, "Submitted" once he hands it to the office.</summary>
    public string Status { get; set; } = "Draft";

    /// <summary>
    /// "Existing" — a survey of a system already on site (cameras with their condition, installed items, stock);
    /// "New" — a new installation: proposed camera locations, materials and manpower only.
    /// </summary>
    public string Kind { get; set; } = "Existing";

    public DateOnly VisitDate { get; set; }

    // 1 — Customer details & location
    public string? CustomerName { get; set; }
    public string? ContactPerson { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? SiteAddress { get; set; }
    public string? BuildingFloor { get; set; }
    /// <summary>Free text or a maps link.</summary>
    public string? MapPin { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    /// <summary>7 — Notes, as JSON: [{ "text": "...", "done": true }].</summary>
    public string NotesJson { get; set; } = "[]";

    /// <summary>
    /// The "Note" printed on the report, one point per line (terms-and-conditions style). Null means the standard
    /// points; an empty string means no note.
    /// </summary>
    public string? ReportNote { get; set; }

    /// <summary>Sign-off names; the signatures are <see cref="SiteVisitMedia"/> of kind Signature.</summary>
    public string? EngineerName { get; set; }
    public string? CustomerRepName { get; set; }

    public Guid CreatedById { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public DateTime? SubmittedAt { get; set; }
    public string? UpdatedByName { get; set; }

    public List<SiteVisitArea> Areas { get; set; } = [];
    public List<SiteVisitItem> Items { get; set; } = [];
    public List<SiteVisitMedia> Media { get; set; } = [];
}

/// <summary>A floor or area of the building: Basement 1, Ground floor, 1st floor, Terrace…</summary>
public class SiteVisitArea : BaseEntity
{
    public Guid SiteVisitId { get; set; }
    public SiteVisit SiteVisit { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; }
}

/// <summary>
/// One row of the report. Section says which part of the PDF it belongs to:
/// Camera (2), Equipment (3: NVR, rack, UPS, switch…), Stock (4), Material (5) or Manpower (6).
/// </summary>
public class SiteVisitItem : BaseEntity
{
    public Guid SiteVisitId { get; set; }
    public SiteVisit SiteVisit { get; set; } = null!;
    public string Section { get; set; } = "Camera";

    /// <summary>The floor a camera is on.</summary>
    public Guid? AreaId { get; set; }
    public SiteVisitArea? Area { get; set; }

    /// <summary>Camera: where it points ("Main entrance"). Equipment/Stock/Material: the item. Manpower: the role.</summary>
    public string? Name { get; set; }
    /// <summary>Camera: Dome, Bullet or PTZ.</summary>
    public string? Kind { get; set; }
    /// <summary>Good, Fair or Faulty.</summary>
    public string? Condition { get; set; }
    public string? BrandModel { get; set; }
    /// <summary>Equipment: model/channels, size (U), rating (VA) or ports/PoE. Material: the specification.</summary>
    public string? Spec { get; set; }
    /// <summary>Quantity, or persons for manpower.</summary>
    public decimal? Quantity { get; set; }
    public decimal? Days { get; set; }
    public string? StoredAt { get; set; }
    public string? Remarks { get; set; }
    /// <summary>The technician's own notes (typed, or what his voice note said).</summary>
    public string? Notes { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>A photo, a voice note or a signature.</summary>
public class SiteVisitMedia : BaseEntity
{
    public Guid SiteVisitId { get; set; }
    public SiteVisit SiteVisit { get; set; } = null!;
    public Guid? ItemId { get; set; }
    public SiteVisitItem? Item { get; set; }

    /// <summary>Photo, Voice or Signature.</summary>
    public string Kind { get; set; } = "Photo";
    /// <summary>For a signature: "Engineer" or "Customer".</summary>
    public string? Role { get; set; }

    public string StorageKey { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public long Size { get; set; }
    public int? DurationSeconds { get; set; }
    /// <summary>A voice note written out as text.</summary>
    public string? Transcript { get; set; }
    /// <summary>The server writing a voice note out: "Pending" while it works, then "Done" or "Failed". Null when the
    /// text was typed by hand or nobody asked.</summary>
    public string? TranscriptStatus { get; set; }
    public string CreatedByName { get; set; } = string.Empty;

    // How a photo sits in its square in the PDF, set with "Adjust" on the photo. Turned first (clockwise, 0/90/180/270),
    // then a square of side min(width, height) / zoom is cut around the centre point (fractions of the turned photo).
    // Null means the middle of the photo, not zoomed.
    public int Rotation { get; set; }
    public double? CropZoom { get; set; }
    public double? CropX { get; set; }
    public double? CropY { get; set; }
}

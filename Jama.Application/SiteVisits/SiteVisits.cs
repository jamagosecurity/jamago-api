using System.Globalization;
using System.Text.Json;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Domain.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.SiteVisits;

// ===== DTOs =====

public sealed record SiteVisitNote(string Text, bool Done);

public sealed record SiteVisitMediaDto(
    Guid Id, Guid? ItemId, string Kind, string? Role, string ContentType, long Size, int? DurationSeconds, string? Transcript,
    string? TranscriptStatus, DateTime CreatedAt, string CreatedByName, int Rotation, double Zoom, double FocusX, double FocusY);

public sealed record SiteVisitAreaDto(Guid Id, string Name, int SortOrder);

public sealed record SiteVisitItemDto(
    Guid Id, string Section, Guid? AreaId, string? Name, string? Kind, string? Condition, string? BrandModel, string? Spec,
    decimal? Quantity, decimal? Days, string? StoredAt, string? Remarks, string? Notes, int SortOrder,
    IReadOnlyList<SiteVisitMediaDto> Photos, IReadOnlyList<SiteVisitMediaDto> Voices);

public sealed record SiteVisitDto(
    Guid Id, string Number, string Status, DateOnly VisitDate, string? CustomerName, string? ContactPerson, string? Phone,
    string? Email, string? SiteAddress, string? BuildingFloor, string? MapPin, double? Latitude, double? Longitude,
    IReadOnlyList<SiteVisitNote> Notes, string? EngineerName, string? CustomerRepName,
    SiteVisitMediaDto? EngineerSignature, SiteVisitMediaDto? CustomerSignature,
    string CreatedByName, DateTime CreatedAt, DateTime? UpdatedAt, string? UpdatedByName, DateTime? SubmittedAt,
    IReadOnlyList<SiteVisitAreaDto> Areas, IReadOnlyList<SiteVisitItemDto> Items, bool CanEdit, bool CanManage, string ReportNote,
    string Kind);

/// <summary>One card in the list. PartsDone counts the seven parts of the form ticked, with the same rules as the
/// editor's ticks; CoverPhotoId is the first photo taken; CanDelete is the office, or the technician on his own draft.</summary>
public sealed record SiteVisitBriefDto(
    Guid Id, string Number, string Status, DateOnly VisitDate, string? CustomerName, string? SiteAddress, int Cameras,
    int Faulty, int Photos, int VoiceNotes, string CreatedByName, DateTime CreatedAt, DateTime? UpdatedAt, DateTime? SubmittedAt,
    Guid? CoverPhotoId, int Floors, int PartsDone, bool CanDelete,
    int CoverRotation, double? CoverZoom, double? CoverX, double? CoverY, string Kind);

public sealed record SiteVisitFile(Stream Content, string ContentType, string FileName);

// ===== Rules =====

public static class SiteVisitRules
{
    public const string Draft = "Draft";
    /// <summary>The two kinds of report: a survey of an existing system, or a new installation.</summary>
    public const string ExistingSite = "Existing";
    public const string NewSite = "New";
    public static string KindOf(string? kind) => Pick(kind, [ExistingSite, NewSite]) ?? ExistingSite;
    public const string Submitted = "Submitted";

    public static readonly string[] Sections = ["Camera", "Equipment", "Stock", "Material", "Manpower"];
    public static readonly string[] CameraKinds = ["Dome", "Bullet", "PTZ", "Turret", "Fisheye", "Box"];
    public static readonly string[] Conditions = ["Good", "Fair", "Faulty"];

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static DateOnly DohaToday(TimeProvider clock) => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime.AddHours(3));

    public static bool CanManage(ICurrentUser user) =>
        user.Role == Roles.Admin || user.IsSuperAdmin || user.Has(Permissions.SiteVisitManage);

    public static bool CanWork(ICurrentUser user) =>
        CanManage(user) || user.Role == Roles.Technician || user.Role == Roles.Staff || user.Has(Permissions.SiteVisitWork);

    public static bool CanRead(ICurrentUser user) => CanWork(user);

    /// <summary>
    /// The one who made the report can keep updating it, also after submitting it (notes, photos, anything);
    /// the office can always correct one. Everyone else only reads it.
    /// </summary>
    public static bool CanEdit(ICurrentUser user, SiteVisit visit) =>
        CanManage(user) || (CanWork(user) && visit.CreatedById == user.UserId);

    public static string? Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var t = value.Trim();
        return t.Length > max ? t[..max] : t;
    }

    public static string? Pick(string? value, string[] allowed) =>
        allowed.FirstOrDefault(a => a.Equals((value ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The standard points of the report's Note, used until someone changes them on the report.</summary>
    public const string DefaultReportNote =
        "The Cameras listed in this report will be relocated to maximize the field of view (FOV) and reduce the number of cameras while meeting MOI requirements.\n" +
        "The Existing Network Switches are MOI-approved and will be reused to reduce project costs. A total of 11 × 24-port PoE switches are already deployed on-site, while another 6 are listed in the delivery note but have not yet been deployed. Additional switches will be required to maintain a minimum of 20% spare ports and a maximum network cable distance of 90 meters per camera, as per MOI requirements.\n" +
        "The Existing Wisenet NVR will not be reused, as 4 Dahua EVS (Enterprise Video Storage) units are already listed in the delivery note. However, an additional dedicated EVS unit will be required for failover to ensure system redundancy and recording reliability, as per MOI requirements.\n" +
        "The Relocation of some cameras may vary depending on the limitations of the existing cable lengths and conduit routes on-site.";

    public static string ReportNoteOf(SiteVisit v) => v.ReportNote ?? DefaultReportNote;

    /// <summary>The Note as bullet points: one per line, any typed "*", "-" or "•" in front taken off.</summary>
    public static IReadOnlyList<string> ReportNotePoints(SiteVisit v) =>
        ReportNoteOf(v).Split('\n').Select(l => l.Trim().TrimStart('*', '-', '•').Trim()).Where(l => l.Length > 0).ToList();

    public static IReadOnlyList<SiteVisitNote> ReadNotes(string json)
    {
        try { return JsonSerializer.Deserialize<List<SiteVisitNote>>(json, Json) ?? []; }
        catch (JsonException) { return []; }
    }

    public static SiteVisitMediaDto ToDto(SiteVisitMedia m) =>
        new(m.Id, m.ItemId, m.Kind, m.Role, m.ContentType, m.Size, m.DurationSeconds, m.Transcript, m.TranscriptStatus, m.CreatedAt, m.CreatedByName,
            m.Rotation, m.CropZoom ?? 1, m.CropX ?? 0.5, m.CropY ?? 0.5);

    public static SiteVisitDto ToDto(SiteVisit v, ICurrentUser user)
    {
        var media = v.Media.OrderBy(m => m.CreatedAt).ToList();
        SiteVisitMediaDto? Signature(string role) =>
            media.Where(m => m.Kind == "Signature" && m.Role == role).Select(ToDto).LastOrDefault();
        return new SiteVisitDto(
            v.Id, v.Number, v.Status, v.VisitDate, v.CustomerName, v.ContactPerson, v.Phone, v.Email, v.SiteAddress,
            v.BuildingFloor, v.MapPin, v.Latitude, v.Longitude, ReadNotes(v.NotesJson), v.EngineerName, v.CustomerRepName,
            Signature("Engineer"), Signature("Customer"), v.CreatedByName, v.CreatedAt, v.UpdatedAt, v.UpdatedByName, v.SubmittedAt,
            v.Areas.OrderBy(a => a.SortOrder).ThenBy(a => a.CreatedAt).Select(a => new SiteVisitAreaDto(a.Id, a.Name, a.SortOrder)).ToList(),
            v.Items.OrderBy(i => i.SortOrder).ThenBy(i => i.CreatedAt).Select(i => new SiteVisitItemDto(
                i.Id, i.Section, i.AreaId, i.Name, i.Kind, i.Condition, i.BrandModel, i.Spec, i.Quantity, i.Days, i.StoredAt,
                i.Remarks, i.Notes, i.SortOrder,
                media.Where(m => m.ItemId == i.Id && m.Kind == "Photo").Select(ToDto).ToList(),
                media.Where(m => m.ItemId == i.Id && m.Kind == "Voice").Select(ToDto).ToList())).ToList(),
            CanEdit(user, v), CanManage(user), ReportNoteOf(v), v.Kind);
    }

    /// <summary>The visit with its floors, rows and media: four small queries (tracking joins them up), never one wide join.</summary>
    internal static async Task<SiteVisit?> LoadAsync(IApplicationDbContext db, Guid id, CancellationToken ct)
    {
        var v = await db.SiteVisits.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (v is null) return null;
        await db.SiteVisitAreas.Where(a => a.SiteVisitId == id).LoadAsync(ct);
        await db.SiteVisitItems.Where(i => i.SiteVisitId == id).LoadAsync(ct);
        await db.SiteVisitMedia.Where(m => m.SiteVisitId == id).LoadAsync(ct);
        return v;
    }

    /// <summary>"Ali Khan &lt;ali@jamago.qa&gt;" (the audit form) to "Ali Khan", for the report itself.</summary>
    public static string? PersonName(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName)) return displayName;
        var cut = displayName.IndexOf('<');
        return cut > 0 ? displayName[..cut].Trim() : displayName.Trim();
    }

    internal static void Touch(SiteVisit v, ICurrentUser user, TimeProvider clock)
    {
        v.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        v.UpdatedByName = user.DisplayName;
    }

    /// <summary>
    /// Rows the paper form already prints — the four installed-equipment boxes and the three required-material
    /// lines — so the technician fills them in rather than typing them.
    /// </summary>
    internal static IEnumerable<SiteVisitItem> Starters(Guid visitId, DateTime now, string kind = ExistingSite)
    {
        var order = 0;
        // A new site has nothing installed yet, so no installed-item rows to fill in.
        var installed = kind == NewSite ? [] : new[] { ("NVR", "Model / Ch."), ("Rack", "Size (U)"), ("UPS", "Rating (VA)"), ("Switch", "Ports / PoE") };
        foreach (var (name, spec) in installed)
            yield return new SiteVisitItem
            {
                Id = Guid.CreateVersion7(), SiteVisitId = visitId, Section = "Equipment", Name = name, Kind = spec,
                SortOrder = order += 10, CreatedAt = now,
            };
        foreach (var name in new[] { "CCTV Cameras", "NVRs", "Storage (HDD)" })
            yield return new SiteVisitItem
            {
                Id = Guid.CreateVersion7(), SiteVisitId = visitId, Section = "Material", Name = name, SortOrder = order += 10, CreatedAt = now,
            };
    }
}

// ===== Queries =====

public sealed record GetSiteVisitsQuery(string? Search, string? Status, bool MineOnly, string? Kind = null)
    : IRequest<ApiResult<IReadOnlyList<SiteVisitBriefDto>>>;

public sealed class GetSiteVisitsHandler(IApplicationDbContext db, ICurrentUser user)
    : IRequestHandler<GetSiteVisitsQuery, ApiResult<IReadOnlyList<SiteVisitBriefDto>>>
{
    public async Task<ApiResult<IReadOnlyList<SiteVisitBriefDto>>> Handle(GetSiteVisitsQuery r, CancellationToken ct)
    {
        if (!SiteVisitRules.CanRead(user)) return ApiResult<IReadOnlyList<SiteVisitBriefDto>>.Failure("Not available.");
        var q = db.SiteVisits.AsNoTracking();
        if (r.MineOnly) q = q.Where(v => v.CreatedById == user.UserId);
        if (SiteVisitRules.Pick(r.Status, [SiteVisitRules.Draft, SiteVisitRules.Submitted]) is { } status) q = q.Where(v => v.Status == status);
        if (!string.IsNullOrWhiteSpace(r.Kind)) { var kind = SiteVisitRules.KindOf(r.Kind); q = q.Where(v => v.Kind == kind); }
        if (!string.IsNullOrWhiteSpace(r.Search))
        {
            var s = r.Search.Trim().ToLower();
            q = q.Where(v => v.Number.ToLower().Contains(s)
                || (v.CustomerName != null && v.CustomerName.ToLower().Contains(s))
                || (v.SiteAddress != null && v.SiteAddress.ToLower().Contains(s))
                || (v.ContactPerson != null && v.ContactPerson.ToLower().Contains(s))
                || v.CreatedByName.ToLower().Contains(s));
        }

        var canManage = SiteVisitRules.CanManage(user);
        var canWork = SiteVisitRules.CanWork(user);
        var me = user.UserId;
        var rows = await q.OrderByDescending(v => v.CreatedAt).Take(300)
            .Select(v => new SiteVisitBriefDto(
                v.Id, v.Number, v.Status, v.VisitDate, v.CustomerName, v.SiteAddress,
                v.Items.Count(i => i.Section == "Camera"),
                v.Items.Count(i => i.Section == "Camera" && i.Condition == "Faulty"),
                v.Media.Count(m => m.Kind == "Photo"),
                v.Media.Count(m => m.Kind == "Voice"),
                v.CreatedByName, v.CreatedAt, v.UpdatedAt, v.SubmittedAt,
                v.Media.Where(m => m.Kind == "Photo").OrderBy(m => m.CreatedAt).Select(m => (Guid?)m.Id).FirstOrDefault(),
                v.Areas.Count,
                // The ticks of the editor: customer, cameras, installed items, stock, materials, manpower, sign-off.
                // A new site has five: no installed items or stock, and its cameras have no condition.
                (!string.IsNullOrEmpty(v.CustomerName) && !string.IsNullOrEmpty(v.SiteAddress)
                    && (!string.IsNullOrEmpty(v.ContactPerson) || !string.IsNullOrEmpty(v.Phone)) ? 1 : 0)
                + (v.Items.Any(i => i.Section == "Camera") && v.Items.Where(i => i.Section == "Camera").All(i =>
                    !string.IsNullOrEmpty(i.Kind) && (v.Kind == SiteVisitRules.NewSite || !string.IsNullOrEmpty(i.Condition))
                    && v.Media.Any(m => m.ItemId == i.Id && m.Kind == "Photo")) ? 1 : 0)
                + (v.Kind != SiteVisitRules.NewSite && v.Items.Any(i => i.Section == "Equipment")
                    && v.Items.Where(i => i.Section == "Equipment").All(i => !string.IsNullOrEmpty(i.Condition)) ? 1 : 0)
                + (v.Kind != SiteVisitRules.NewSite && v.Items.Any(i => i.Section == "Stock")
                    && v.Items.Where(i => i.Section == "Stock").All(i => !string.IsNullOrEmpty(i.Name) && i.Quantity != null) ? 1 : 0)
                + (v.Items.Any(i => i.Section == "Material" && i.Quantity > 0) ? 1 : 0)
                + (v.Items.Any(i => i.Section == "Manpower" && i.Quantity > 0 && i.Days > 0) ? 1 : 0)
                + (!string.IsNullOrEmpty(v.EngineerName) && v.Media.Any(m => m.Kind == "Signature" && m.Role == "Engineer") ? 1 : 0),
                // Deleting stays as before: the maker only while in progress; the office always.
                canManage || (canWork && v.CreatedById == me && v.Status == SiteVisitRules.Draft),
                // The cover photo's frame, so the card shows it as adjusted.
                v.Media.Where(m => m.Kind == "Photo").OrderBy(m => m.CreatedAt).Select(m => m.Rotation).FirstOrDefault(),
                v.Media.Where(m => m.Kind == "Photo").OrderBy(m => m.CreatedAt).Select(m => m.CropZoom).FirstOrDefault(),
                v.Media.Where(m => m.Kind == "Photo").OrderBy(m => m.CreatedAt).Select(m => m.CropX).FirstOrDefault(),
                v.Media.Where(m => m.Kind == "Photo").OrderBy(m => m.CreatedAt).Select(m => m.CropY).FirstOrDefault(),
                v.Kind))
            .ToListAsync(ct);
        return ApiResult<IReadOnlyList<SiteVisitBriefDto>>.Success(rows);
    }
}

public sealed record GetSiteVisitQuery(Guid Id) : IRequest<ApiResult<SiteVisitDto>>;

public sealed class GetSiteVisitHandler(IApplicationDbContext db, ICurrentUser user) : IRequestHandler<GetSiteVisitQuery, ApiResult<SiteVisitDto>>
{
    public async Task<ApiResult<SiteVisitDto>> Handle(GetSiteVisitQuery r, CancellationToken ct)
    {
        var v = await SiteVisitRules.LoadAsync(db, r.Id, ct);
        if (v is null || !SiteVisitRules.CanRead(user)) return ApiResult<SiteVisitDto>.Failure("Site visit not found.");
        return ApiResult<SiteVisitDto>.Success(SiteVisitRules.ToDto(v, user));
    }
}

public sealed record GetSiteVisitMediaQuery(Guid MediaId) : IRequest<ApiResult<SiteVisitFile>>;

public sealed class GetSiteVisitMediaHandler(IApplicationDbContext db, ICurrentUser user, IFileStorage storage)
    : IRequestHandler<GetSiteVisitMediaQuery, ApiResult<SiteVisitFile>>
{
    public async Task<ApiResult<SiteVisitFile>> Handle(GetSiteVisitMediaQuery r, CancellationToken ct)
    {
        var m = await db.SiteVisitMedia.AsNoTracking().Include(x => x.SiteVisit).FirstOrDefaultAsync(x => x.Id == r.MediaId, ct);
        if (m is null || !SiteVisitRules.CanRead(user)) return ApiResult<SiteVisitFile>.Failure("File not found.");
        var stream = await storage.OpenReadAsync(m.StorageKey, ct);
        if (stream is null) return ApiResult<SiteVisitFile>.Failure("The file is missing.");
        var ext = Path.GetExtension(m.StorageKey);
        return ApiResult<SiteVisitFile>.Success(new(stream, m.ContentType, $"{m.SiteVisit.Number}-{m.Kind.ToLowerInvariant()}{ext}"));
    }
}

// ===== Report =====

/// <param name="Kind">"Existing" (default) or "New".</param>
public sealed record CreateSiteVisitCommand(string? CustomerName, string? SiteAddress, string? Kind = null) : IRequest<ApiResult<SiteVisitDto>>;

public sealed class CreateSiteVisitHandler(IApplicationDbContext db, ICurrentUser user, TimeProvider clock)
    : IRequestHandler<CreateSiteVisitCommand, ApiResult<SiteVisitDto>>
{
    public async Task<ApiResult<SiteVisitDto>> Handle(CreateSiteVisitCommand r, CancellationToken ct)
    {
        if (!SiteVisitRules.CanWork(user)) return ApiResult<SiteVisitDto>.Failure("You cannot make site visit reports.");
        var now = clock.GetUtcNow().UtcDateTime;
        var next = await db.NextSequenceValueAsync(DocumentSequences.SiteVisitNumbers, ct);
        var v = new SiteVisit
        {
            Id = Guid.CreateVersion7(),
            Number = string.Create(CultureInfo.InvariantCulture, $"SV-JG-{next:00000}"),
            Status = SiteVisitRules.Draft,
            Kind = SiteVisitRules.KindOf(r.Kind),
            // The standard Note points are about an existing system, so a new site starts with an empty Note.
            ReportNote = SiteVisitRules.KindOf(r.Kind) == SiteVisitRules.NewSite ? "" : null,
            VisitDate = SiteVisitRules.DohaToday(clock),
            CustomerName = SiteVisitRules.Clean(r.CustomerName, 200),
            SiteAddress = SiteVisitRules.Clean(r.SiteAddress, 500),
            EngineerName = SiteVisitRules.Clean(SiteVisitRules.PersonName(user.DisplayName), 200),
            CreatedById = user.UserId,
            CreatedByName = user.DisplayName ?? "Technician",
            CreatedAt = now,
        };
        db.SiteVisits.Add(v);
        db.SiteVisitItems.AddRange(SiteVisitRules.Starters(v.Id, now, v.Kind));
        await db.SaveChangesAsync(ct);
        var saved = await SiteVisitRules.LoadAsync(db, v.Id, ct);
        return ApiResult<SiteVisitDto>.Success(SiteVisitRules.ToDto(saved!, user));
    }
}

public sealed record UpdateSiteVisitCommand : IRequest<ApiResult<SiteVisitDto>>
{
    public Guid Id { get; init; }
    public DateOnly? VisitDate { get; init; }
    public string? CustomerName { get; init; }
    public string? ContactPerson { get; init; }
    public string? Phone { get; init; }
    public string? Email { get; init; }
    public string? SiteAddress { get; init; }
    public string? BuildingFloor { get; init; }
    public string? MapPin { get; init; }
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    public IReadOnlyList<SiteVisitNote>? Notes { get; init; }
    public string? EngineerName { get; init; }
    public string? CustomerRepName { get; init; }
    /// <summary>The report's Note, one point per line. Null leaves it as it is; empty removes it.</summary>
    public string? ReportNote { get; init; }
}

public sealed class UpdateSiteVisitHandler(IApplicationDbContext db, ICurrentUser user, TimeProvider clock)
    : IRequestHandler<UpdateSiteVisitCommand, ApiResult<SiteVisitDto>>
{
    public async Task<ApiResult<SiteVisitDto>> Handle(UpdateSiteVisitCommand r, CancellationToken ct)
    {
        var v = await SiteVisitRules.LoadAsync(db, r.Id, ct);
        if (v is null || !SiteVisitRules.CanWork(user)) return ApiResult<SiteVisitDto>.Failure("Site visit not found.");
        if (!SiteVisitRules.CanEdit(user, v)) return ApiResult<SiteVisitDto>.Failure("This report has been submitted. Ask the office to send it back to you.");

        v.VisitDate = r.VisitDate ?? v.VisitDate;
        v.CustomerName = SiteVisitRules.Clean(r.CustomerName, 200);
        v.ContactPerson = SiteVisitRules.Clean(r.ContactPerson, 200);
        v.Phone = SiteVisitRules.Clean(r.Phone, 60);
        v.Email = SiteVisitRules.Clean(r.Email, 200);
        v.SiteAddress = SiteVisitRules.Clean(r.SiteAddress, 500);
        v.BuildingFloor = SiteVisitRules.Clean(r.BuildingFloor, 200);
        v.MapPin = SiteVisitRules.Clean(r.MapPin, 500);
        v.Latitude = r.Latitude is >= -90 and <= 90 ? r.Latitude : null;
        v.Longitude = r.Longitude is >= -180 and <= 180 ? r.Longitude : null;
        if (r.Notes is not null)
            v.NotesJson = JsonSerializer.Serialize(
                r.Notes.Where(n => !string.IsNullOrWhiteSpace(n.Text)).Take(40)
                    .Select(n => new SiteVisitNote(SiteVisitRules.Clean(n.Text, 500)!, n.Done)).ToList(),
                SiteVisitRules.Json);
        v.EngineerName = SiteVisitRules.Clean(r.EngineerName, 200);
        v.CustomerRepName = SiteVisitRules.Clean(r.CustomerRepName, 200);
        if (r.ReportNote is not null)
        {
            var note = r.ReportNote.Replace("\r", "").Trim();
            v.ReportNote = note.Length > 4000 ? note[..4000] : note;
        }
        SiteVisitRules.Touch(v, user, clock);
        await db.SaveChangesAsync(ct);
        return ApiResult<SiteVisitDto>.Success(SiteVisitRules.ToDto(v, user));
    }
}

/// <summary>Submit (technician hands it to the office) or reopen (the office sends it back).</summary>
public sealed record SetSiteVisitStatusCommand(Guid Id, bool Submit) : IRequest<ApiResult<SiteVisitDto>>;

public sealed class SetSiteVisitStatusHandler(IApplicationDbContext db, ICurrentUser user, TimeProvider clock)
    : IRequestHandler<SetSiteVisitStatusCommand, ApiResult<SiteVisitDto>>
{
    public async Task<ApiResult<SiteVisitDto>> Handle(SetSiteVisitStatusCommand r, CancellationToken ct)
    {
        var v = await SiteVisitRules.LoadAsync(db, r.Id, ct);
        if (v is null || !SiteVisitRules.CanWork(user)) return ApiResult<SiteVisitDto>.Failure("Site visit not found.");
        if (r.Submit)
        {
            if (!SiteVisitRules.CanEdit(user, v) || v.Status == SiteVisitRules.Submitted)
                return ApiResult<SiteVisitDto>.Failure("This report is already submitted.");
            if (string.IsNullOrWhiteSpace(v.CustomerName)) return ApiResult<SiteVisitDto>.Failure("Fill in the customer before submitting.");
            if (!v.Items.Any(i => i.Section == "Camera") && !v.Items.Any(i => i.Section == "Equipment" && i.Condition != null))
                return ApiResult<SiteVisitDto>.Failure("Add at least one camera or installed item before submitting.");
            v.Status = SiteVisitRules.Submitted;
            v.SubmittedAt = clock.GetUtcNow().UtcDateTime;
        }
        else
        {
            if (!SiteVisitRules.CanManage(user)) return ApiResult<SiteVisitDto>.Failure("Only the office can send a report back.");
            v.Status = SiteVisitRules.Draft;
            v.SubmittedAt = null;
        }
        SiteVisitRules.Touch(v, user, clock);
        await db.SaveChangesAsync(ct);
        return ApiResult<SiteVisitDto>.Success(SiteVisitRules.ToDto(v, user));
    }
}

public sealed record DeleteSiteVisitCommand(Guid Id) : IRequest<ApiResult<bool>>;

public sealed class DeleteSiteVisitHandler(IApplicationDbContext db, ICurrentUser user, IFileStorage storage)
    : IRequestHandler<DeleteSiteVisitCommand, ApiResult<bool>>
{
    public async Task<ApiResult<bool>> Handle(DeleteSiteVisitCommand r, CancellationToken ct)
    {
        var v = await SiteVisitRules.LoadAsync(db, r.Id, ct);
        if (v is null || !SiteVisitRules.CanWork(user)) return ApiResult<bool>.Failure("Site visit not found.");
        // A technician may throw away his own unfinished draft; anything submitted is the office's to delete.
        if (!SiteVisitRules.CanManage(user) && v.CreatedById != user.UserId)
            return ApiResult<bool>.Failure("Only the technician who made this report, or the office, can delete it.");
        if (!SiteVisitRules.CanManage(user) && v.Status != SiteVisitRules.Draft)
            return ApiResult<bool>.Failure("A submitted report can only be deleted by the office.");
        var keys = v.Media.Select(m => m.StorageKey).ToList();
        db.SiteVisits.Remove(v);
        await db.SaveChangesAsync(ct);
        foreach (var key in keys) await storage.DeleteAsync(key, ct);
        return ApiResult<bool>.Success(true);
    }
}

// ===== Floors / areas =====

public sealed record SaveSiteVisitAreaCommand(Guid VisitId, Guid? AreaId, string? Name, int? SortOrder) : IRequest<ApiResult<SiteVisitDto>>;

public sealed class SaveSiteVisitAreaHandler(IApplicationDbContext db, ICurrentUser user, TimeProvider clock)
    : IRequestHandler<SaveSiteVisitAreaCommand, ApiResult<SiteVisitDto>>
{
    public async Task<ApiResult<SiteVisitDto>> Handle(SaveSiteVisitAreaCommand r, CancellationToken ct)
    {
        var v = await SiteVisitRules.LoadAsync(db, r.VisitId, ct);
        if (v is null || !SiteVisitRules.CanWork(user)) return ApiResult<SiteVisitDto>.Failure("Site visit not found.");
        if (!SiteVisitRules.CanEdit(user, v)) return ApiResult<SiteVisitDto>.Failure("This report has been submitted.");
        var name = SiteVisitRules.Clean(r.Name, 100);
        if (name is null) return ApiResult<SiteVisitDto>.Failure("Name the floor or area.");
        if (v.Areas.Any(a => a.Id != r.AreaId && a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return ApiResult<SiteVisitDto>.Failure($"\"{name}\" is already in this report.");

        if (r.AreaId is Guid id)
        {
            var area = v.Areas.FirstOrDefault(a => a.Id == id);
            if (area is null) return ApiResult<SiteVisitDto>.Failure("Floor not found.");
            area.Name = name;
            if (r.SortOrder is int order) area.SortOrder = order;
            area.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        }
        else
        {
            var area = new SiteVisitArea
            {
                Id = Guid.CreateVersion7(), SiteVisitId = v.Id, Name = name,
                SortOrder = r.SortOrder ?? (v.Areas.Count == 0 ? 10 : v.Areas.Max(a => a.SortOrder) + 10),
                CreatedAt = clock.GetUtcNow().UtcDateTime,
            };
            db.SiteVisitAreas.Add(area);
            // Adding to the tracked set already puts it in v.Areas; adding it by hand too listed it twice in the reply.
            if (!v.Areas.Contains(area)) v.Areas.Add(area);
        }
        SiteVisitRules.Touch(v, user, clock);
        await db.SaveChangesAsync(ct);
        return ApiResult<SiteVisitDto>.Success(SiteVisitRules.ToDto(v, user));
    }
}

public sealed record DeleteSiteVisitAreaCommand(Guid VisitId, Guid AreaId) : IRequest<ApiResult<SiteVisitDto>>;

public sealed class DeleteSiteVisitAreaHandler(IApplicationDbContext db, ICurrentUser user, IFileStorage storage, TimeProvider clock)
    : IRequestHandler<DeleteSiteVisitAreaCommand, ApiResult<SiteVisitDto>>
{
    public async Task<ApiResult<SiteVisitDto>> Handle(DeleteSiteVisitAreaCommand r, CancellationToken ct)
    {
        var v = await SiteVisitRules.LoadAsync(db, r.VisitId, ct);
        if (v is null || !SiteVisitRules.CanWork(user)) return ApiResult<SiteVisitDto>.Failure("Site visit not found.");
        if (!SiteVisitRules.CanEdit(user, v)) return ApiResult<SiteVisitDto>.Failure("This report has been submitted.");
        var area = v.Areas.FirstOrDefault(a => a.Id == r.AreaId);
        if (area is null) return ApiResult<SiteVisitDto>.Failure("Floor not found.");

        var itemIds = v.Items.Where(i => i.AreaId == area.Id).Select(i => i.Id).ToHashSet();
        var media = v.Media.Where(m => m.ItemId is Guid id && itemIds.Contains(id)).ToList();
        db.SiteVisitMedia.RemoveRange(media);
        db.SiteVisitItems.RemoveRange(v.Items.Where(i => itemIds.Contains(i.Id)));
        db.SiteVisitAreas.Remove(area);
        SiteVisitRules.Touch(v, user, clock);
        await db.SaveChangesAsync(ct);
        foreach (var m in media) await storage.DeleteAsync(m.StorageKey, ct);
        v.Areas.Remove(area);
        v.Items.RemoveAll(i => itemIds.Contains(i.Id));
        v.Media.RemoveAll(m => media.Contains(m));
        return ApiResult<SiteVisitDto>.Success(SiteVisitRules.ToDto(v, user));
    }
}

// ===== Cameras and other rows =====

public sealed record SaveSiteVisitItemCommand : IRequest<ApiResult<SiteVisitItemDto>>
{
    public Guid VisitId { get; init; }
    public Guid? ItemId { get; init; }
    public string? Section { get; init; }
    public Guid? AreaId { get; init; }
    public string? Name { get; init; }
    public string? Kind { get; init; }
    public string? Condition { get; init; }
    public string? BrandModel { get; init; }
    public string? Spec { get; init; }
    public decimal? Quantity { get; init; }
    public decimal? Days { get; init; }
    public string? StoredAt { get; init; }
    public string? Remarks { get; init; }
    public string? Notes { get; init; }
}

public sealed class SaveSiteVisitItemHandler(IApplicationDbContext db, ICurrentUser user, TimeProvider clock)
    : IRequestHandler<SaveSiteVisitItemCommand, ApiResult<SiteVisitItemDto>>
{
    public async Task<ApiResult<SiteVisitItemDto>> Handle(SaveSiteVisitItemCommand r, CancellationToken ct)
    {
        static ApiResult<SiteVisitItemDto> Fail(string m) => ApiResult<SiteVisitItemDto>.Failure(m);
        var v = await SiteVisitRules.LoadAsync(db, r.VisitId, ct);
        if (v is null || !SiteVisitRules.CanWork(user)) return Fail("Site visit not found.");
        if (!SiteVisitRules.CanEdit(user, v)) return Fail("This report has been submitted.");

        var now = clock.GetUtcNow().UtcDateTime;
        SiteVisitItem item;
        if (r.ItemId is Guid id)
        {
            item = v.Items.FirstOrDefault(i => i.Id == id)!;
            if (item is null) return Fail("Item not found.");
            item.UpdatedAt = now;
        }
        else
        {
            var section = SiteVisitRules.Pick(r.Section, SiteVisitRules.Sections);
            if (section is null) return Fail("Unknown part of the report.");
            item = new SiteVisitItem
            {
                Id = Guid.CreateVersion7(), SiteVisitId = v.Id, Section = section,
                SortOrder = v.Items.Count == 0 ? 10 : v.Items.Max(i => i.SortOrder) + 10, CreatedAt = now,
            };
            db.SiteVisitItems.Add(item);
            if (!v.Items.Contains(item)) v.Items.Add(item); // same as floors: never listed twice
        }

        if (item.Section == "Camera")
        {
            if (r.AreaId is null || v.Areas.All(a => a.Id != r.AreaId)) return Fail("Choose the floor this camera is on.");
            item.AreaId = r.AreaId;
            // One of the listed types, or "Other" written in by hand.
            item.Kind = SiteVisitRules.Pick(r.Kind, SiteVisitRules.CameraKinds) ?? SiteVisitRules.Clean(r.Kind, 40);
        }
        else
        {
            item.AreaId = null;
            item.Kind = SiteVisitRules.Clean(r.Kind, 40);
        }

        if (r.Quantity is < 0 or > 1_000_000 || r.Days is < 0 or > 10_000) return Fail("Check the quantity.");
        item.Name = SiteVisitRules.Clean(r.Name, 200);
        item.Condition = SiteVisitRules.Pick(r.Condition, SiteVisitRules.Conditions);
        item.BrandModel = SiteVisitRules.Clean(r.BrandModel, 200);
        item.Spec = SiteVisitRules.Clean(r.Spec, 300);
        item.Quantity = r.Quantity;
        item.Days = r.Days;
        item.StoredAt = SiteVisitRules.Clean(r.StoredAt, 200);
        item.Remarks = SiteVisitRules.Clean(r.Remarks, 1000);
        item.Notes = SiteVisitRules.Clean(r.Notes, 4000);
        SiteVisitRules.Touch(v, user, clock);
        await db.SaveChangesAsync(ct);
        return ApiResult<SiteVisitItemDto>.Success(SiteVisitRules.ToDto(v, user).Items.First(i => i.Id == item.Id));
    }
}

/// <summary>
/// Puts the rows of one part of the report (e.g. Installed items) in the order given, after a drag on the screen:
/// the first id becomes row 1. Rows of that part that are not listed keep their place after the listed ones.
/// </summary>
public sealed record ReorderSiteVisitItemsCommand(Guid VisitId, IReadOnlyList<Guid> ItemIds) : IRequest<ApiResult<bool>>;

public sealed class ReorderSiteVisitItemsHandler(IApplicationDbContext db, ICurrentUser user, TimeProvider clock)
    : IRequestHandler<ReorderSiteVisitItemsCommand, ApiResult<bool>>
{
    public async Task<ApiResult<bool>> Handle(ReorderSiteVisitItemsCommand r, CancellationToken ct)
    {
        var v = await SiteVisitRules.LoadAsync(db, r.VisitId, ct);
        if (v is null || !SiteVisitRules.CanWork(user)) return ApiResult<bool>.Failure("Site visit not found.");
        if (!SiteVisitRules.CanEdit(user, v)) return ApiResult<bool>.Failure("This report has been submitted.");
        var ids = (r.ItemIds ?? []).Distinct().ToList();
        if (ids.Count == 0) return ApiResult<bool>.Failure("Nothing to reorder.");
        var listed = ids.Select(id => v.Items.FirstOrDefault(i => i.Id == id)).ToList();
        if (listed.Any(i => i is null)) return ApiResult<bool>.Failure("Item not found.");
        var section = listed[0]!.Section;
        if (listed.Any(i => i!.Section != section)) return ApiResult<bool>.Failure("Rows from different parts of the report.");

        // Listed rows first, in the given order; any other row of the same part after them, in its old order.
        var rest = v.Items.Where(i => i.Section == section && !ids.Contains(i.Id))
            .OrderBy(i => i.SortOrder).ThenBy(i => i.CreatedAt).ToList();
        var order = 0;
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var item in listed.Select(i => i!).Concat(rest))
        {
            item.SortOrder = order += 10;
            item.UpdatedAt = now;
        }
        SiteVisitRules.Touch(v, user, clock);
        await db.SaveChangesAsync(ct);
        return ApiResult<bool>.Success(true);
    }
}

public sealed record DeleteSiteVisitItemCommand(Guid VisitId, Guid ItemId) : IRequest<ApiResult<bool>>;

public sealed class DeleteSiteVisitItemHandler(IApplicationDbContext db, ICurrentUser user, IFileStorage storage, TimeProvider clock)
    : IRequestHandler<DeleteSiteVisitItemCommand, ApiResult<bool>>
{
    public async Task<ApiResult<bool>> Handle(DeleteSiteVisitItemCommand r, CancellationToken ct)
    {
        var v = await SiteVisitRules.LoadAsync(db, r.VisitId, ct);
        if (v is null || !SiteVisitRules.CanWork(user)) return ApiResult<bool>.Failure("Site visit not found.");
        if (!SiteVisitRules.CanEdit(user, v)) return ApiResult<bool>.Failure("This report has been submitted.");
        var item = v.Items.FirstOrDefault(i => i.Id == r.ItemId);
        if (item is null) return ApiResult<bool>.Failure("Item not found.");
        var media = v.Media.Where(m => m.ItemId == item.Id).ToList();
        db.SiteVisitMedia.RemoveRange(media);
        db.SiteVisitItems.Remove(item);
        SiteVisitRules.Touch(v, user, clock);
        await db.SaveChangesAsync(ct);
        foreach (var m in media) await storage.DeleteAsync(m.StorageKey, ct);
        return ApiResult<bool>.Success(true);
    }
}

// ===== Photos, voice notes, signatures =====

public sealed record UploadSiteVisitMediaCommand : IRequest<ApiResult<SiteVisitMediaDto>>
{
    public Guid VisitId { get; init; }
    public Guid? ItemId { get; init; }
    public string? Kind { get; init; }
    public string? Role { get; init; }
    public int? DurationSeconds { get; init; }
    public string? Transcript { get; init; }
    public string? FileName { get; init; }
    public string? ContentType { get; init; }
    public long Size { get; init; }
    public Stream? Content { get; init; }
}

public sealed class UploadSiteVisitMediaHandler(IApplicationDbContext db, ICurrentUser user, IFileStorage storage, TimeProvider clock,
    ISiteVisitTranscriber transcriber)
    : IRequestHandler<UploadSiteVisitMediaCommand, ApiResult<SiteVisitMediaDto>>
{
    private const long MaxPhoto = 15 * 1024 * 1024;
    private const long MaxVoice = 25 * 1024 * 1024;

    public async Task<ApiResult<SiteVisitMediaDto>> Handle(UploadSiteVisitMediaCommand r, CancellationToken ct)
    {
        static ApiResult<SiteVisitMediaDto> Fail(string m) => ApiResult<SiteVisitMediaDto>.Failure(m);
        var kind = SiteVisitRules.Pick(r.Kind, ["Photo", "Voice", "Signature"]);
        if (kind is null) return Fail("Unknown file kind.");
        if (r.Content is null || r.Size <= 0) return Fail("The file is empty.");
        if (r.Size > (kind == "Voice" ? MaxVoice : MaxPhoto)) return Fail("The file is too big.");

        var v = await SiteVisitRules.LoadAsync(db, r.VisitId, ct);
        if (v is null || !SiteVisitRules.CanWork(user)) return Fail("Site visit not found.");
        if (!SiteVisitRules.CanEdit(user, v)) return Fail("This report has been submitted.");
        string? role = null;
        if (kind == "Signature")
        {
            role = SiteVisitRules.Pick(r.Role, ["Engineer", "Customer"]);
            if (role is null) return Fail("Whose signature is this?");
        }
        else if (r.ItemId is null || v.Items.All(i => i.Id != r.ItemId)) return Fail("Item not found.");

        var buffer = new MemoryStream();
        await r.Content.CopyToAsync(buffer, ct);
        var ext = Sniff(buffer.GetBuffer()[..(int)Math.Min(buffer.Length, 32)]);
        var isImage = ext is ".jpg" or ".png" or ".webp";
        if (ext is null || (kind == "Voice") == isImage)
            return Fail(kind == "Voice" ? "This recording could not be read. Record it again." : "Upload a JPG, PNG or WEBP photo.");

        var media = new SiteVisitMedia
        {
            Id = Guid.CreateVersion7(),
            SiteVisitId = v.Id,
            ItemId = kind == "Signature" ? null : r.ItemId,
            Kind = kind,
            Role = role,
            ContentType = ext switch
            {
                ".jpg" => "image/jpeg", ".png" => "image/png", ".webp" => "image/webp",
                ".webm" => "audio/webm", ".ogg" => "audio/ogg", ".m4a" => "audio/mp4", ".wav" => "audio/wav", _ => "audio/mpeg",
            },
            Size = buffer.Length,
            DurationSeconds = kind == "Voice" && r.DurationSeconds is > 0 and < 3600 ? r.DurationSeconds : null,
            Transcript = kind == "Voice" ? SiteVisitRules.Clean(r.Transcript, 8000) : null,
            CreatedByName = user.DisplayName ?? "Technician",
            CreatedAt = clock.GetUtcNow().UtcDateTime,
        };
        media.StorageKey = string.Join('/', "site-visits", v.Id.ToString(), $"{media.Id}{ext}");
        buffer.Position = 0;
        await storage.SaveAsync(buffer, media.StorageKey, ct);

        // A new signature replaces the old one.
        var replaced = kind == "Signature" ? v.Media.Where(m => m.Kind == "Signature" && m.Role == role).ToList() : [];
        db.SiteVisitMedia.RemoveRange(replaced);
        // Every voice note is written out as text on the server too; the recording is always kept.
        var transcribe = kind == "Voice" && media.Transcript is null && transcriber.Enabled;
        if (transcribe) media.TranscriptStatus = "Pending";
        db.SiteVisitMedia.Add(media);
        SiteVisitRules.Touch(v, user, clock);
        await db.SaveChangesAsync(ct);
        foreach (var old in replaced) await storage.DeleteAsync(old.StorageKey, ct);
        if (transcribe) transcriber.Enqueue(media.Id);
        return ApiResult<SiteVisitMediaDto>.Success(SiteVisitRules.ToDto(media));
    }

    /// <summary>What the bytes really are, whatever the phone called the file.</summary>
    private static string? Sniff(byte[] h)
    {
        bool At(int offset, params byte[] magic) => h.Length >= offset + magic.Length && h.AsSpan(offset, magic.Length).SequenceEqual(magic);
        if (At(0, 0xFF, 0xD8, 0xFF)) return ".jpg";
        if (At(0, 0x89, 0x50, 0x4E, 0x47)) return ".png";
        if (At(0, (byte)'R', (byte)'I', (byte)'F', (byte)'F') && At(8, (byte)'W', (byte)'E', (byte)'B', (byte)'P')) return ".webp";
        if (At(0, (byte)'R', (byte)'I', (byte)'F', (byte)'F') && At(8, (byte)'W', (byte)'A', (byte)'V', (byte)'E')) return ".wav";
        if (At(0, 0x1A, 0x45, 0xDF, 0xA3)) return ".webm";
        if (At(0, (byte)'O', (byte)'g', (byte)'g', (byte)'S')) return ".ogg";
        if (At(4, (byte)'f', (byte)'t', (byte)'y', (byte)'p')) return ".m4a";
        if (At(0, (byte)'I', (byte)'D', (byte)'3') || At(0, 0xFF, 0xFB) || At(0, 0xFF, 0xF3)) return ".mp3";
        return null;
    }
}

public sealed record UpdateSiteVisitMediaCommand(Guid MediaId, string? Transcript) : IRequest<ApiResult<SiteVisitMediaDto>>;

public sealed class UpdateSiteVisitMediaHandler(IApplicationDbContext db, ICurrentUser user, TimeProvider clock)
    : IRequestHandler<UpdateSiteVisitMediaCommand, ApiResult<SiteVisitMediaDto>>
{
    public async Task<ApiResult<SiteVisitMediaDto>> Handle(UpdateSiteVisitMediaCommand r, CancellationToken ct)
    {
        var m = await db.SiteVisitMedia.Include(x => x.SiteVisit).FirstOrDefaultAsync(x => x.Id == r.MediaId, ct);
        if (m is null || !SiteVisitRules.CanWork(user)) return ApiResult<SiteVisitMediaDto>.Failure("File not found.");
        if (!SiteVisitRules.CanEdit(user, m.SiteVisit)) return ApiResult<SiteVisitMediaDto>.Failure("This report has been submitted.");
        if (m.Kind != "Voice") return ApiResult<SiteVisitMediaDto>.Failure("Only a voice note has text.");
        m.Transcript = SiteVisitRules.Clean(r.Transcript, 8000);
        m.TranscriptStatus = null; // typed by hand: a server run still in progress must not overwrite it
        m.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        SiteVisitRules.Touch(m.SiteVisit, user, clock);
        await db.SaveChangesAsync(ct);
        return ApiResult<SiteVisitMediaDto>.Success(SiteVisitRules.ToDto(m));
    }
}

/// <summary>Sets how a photo sits in its square in the PDF: turned, zoomed, and which part shows.</summary>
public sealed record SetSiteVisitPhotoFrameCommand(Guid MediaId, int Rotation, double Zoom, double FocusX, double FocusY)
    : IRequest<ApiResult<SiteVisitMediaDto>>;

public sealed class SetSiteVisitPhotoFrameHandler(IApplicationDbContext db, ICurrentUser user, TimeProvider clock)
    : IRequestHandler<SetSiteVisitPhotoFrameCommand, ApiResult<SiteVisitMediaDto>>
{
    public async Task<ApiResult<SiteVisitMediaDto>> Handle(SetSiteVisitPhotoFrameCommand r, CancellationToken ct)
    {
        var m = await db.SiteVisitMedia.Include(x => x.SiteVisit).FirstOrDefaultAsync(x => x.Id == r.MediaId, ct);
        if (m is null || !SiteVisitRules.CanWork(user)) return ApiResult<SiteVisitMediaDto>.Failure("File not found.");
        if (!SiteVisitRules.CanEdit(user, m.SiteVisit)) return ApiResult<SiteVisitMediaDto>.Failure("You cannot change this report.");
        if (m.Kind != "Photo") return ApiResult<SiteVisitMediaDto>.Failure("Only a photo can be adjusted.");
        static double Fit(double v, double lo, double hi, double fallback) => double.IsFinite(v) ? Math.Clamp(v, lo, hi) : fallback;
        m.Rotation = ((r.Rotation % 360) + 360) % 360 / 90 * 90;
        var zoom = Fit(r.Zoom, 1, 4, 1);
        var (x, y) = (Fit(r.FocusX, 0, 1, 0.5), Fit(r.FocusY, 0, 1, 0.5));
        var plain = m.Rotation == 0 && zoom == 1 && Math.Abs(x - 0.5) < 0.0005 && Math.Abs(y - 0.5) < 0.0005;
        (m.CropZoom, m.CropX, m.CropY) = plain ? ((double?)null, (double?)null, (double?)null) : (zoom, x, y);
        m.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        SiteVisitRules.Touch(m.SiteVisit, user, clock);
        await db.SaveChangesAsync(ct);
        return ApiResult<SiteVisitMediaDto>.Success(SiteVisitRules.ToDto(m));
    }
}

/// <summary>
/// Writes a voice note out as text on the server (Whisper, English or Arabic), keeping the recording.
/// Runs in the background: the note shows "Pending" until the text arrives.
/// </summary>
public interface ISiteVisitTranscriber
{
    /// <summary>False when speech-to-text is not installed on this server.</summary>
    bool Enabled { get; }
    void Enqueue(Guid mediaId);
}

public sealed record TranscribeSiteVisitMediaCommand(Guid MediaId) : IRequest<ApiResult<SiteVisitMediaDto>>;

public sealed class TranscribeSiteVisitMediaHandler(IApplicationDbContext db, ICurrentUser user, ISiteVisitTranscriber transcriber, TimeProvider clock)
    : IRequestHandler<TranscribeSiteVisitMediaCommand, ApiResult<SiteVisitMediaDto>>
{
    public async Task<ApiResult<SiteVisitMediaDto>> Handle(TranscribeSiteVisitMediaCommand r, CancellationToken ct)
    {
        var m = await db.SiteVisitMedia.Include(x => x.SiteVisit).FirstOrDefaultAsync(x => x.Id == r.MediaId, ct);
        if (m is null || !SiteVisitRules.CanWork(user)) return ApiResult<SiteVisitMediaDto>.Failure("File not found.");
        if (!SiteVisitRules.CanEdit(user, m.SiteVisit)) return ApiResult<SiteVisitMediaDto>.Failure("This report has been submitted.");
        if (m.Kind != "Voice") return ApiResult<SiteVisitMediaDto>.Failure("Only a voice note can be written out.");
        if (!transcriber.Enabled) return ApiResult<SiteVisitMediaDto>.Failure("Voice-to-text is not set up on this server yet.");
        if (m.TranscriptStatus == "Pending") return ApiResult<SiteVisitMediaDto>.Success(SiteVisitRules.ToDto(m));
        m.TranscriptStatus = "Pending";
        m.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        transcriber.Enqueue(m.Id);
        return ApiResult<SiteVisitMediaDto>.Success(SiteVisitRules.ToDto(m));
    }
}

public sealed record DeleteSiteVisitMediaCommand(Guid MediaId) : IRequest<ApiResult<bool>>;

public sealed class DeleteSiteVisitMediaHandler(IApplicationDbContext db, ICurrentUser user, IFileStorage storage, TimeProvider clock)
    : IRequestHandler<DeleteSiteVisitMediaCommand, ApiResult<bool>>
{
    public async Task<ApiResult<bool>> Handle(DeleteSiteVisitMediaCommand r, CancellationToken ct)
    {
        var m = await db.SiteVisitMedia.Include(x => x.SiteVisit).FirstOrDefaultAsync(x => x.Id == r.MediaId, ct);
        if (m is null || !SiteVisitRules.CanWork(user)) return ApiResult<bool>.Failure("File not found.");
        if (!SiteVisitRules.CanEdit(user, m.SiteVisit)) return ApiResult<bool>.Failure("This report has been submitted.");
        db.SiteVisitMedia.Remove(m);
        SiteVisitRules.Touch(m.SiteVisit, user, clock);
        await db.SaveChangesAsync(ct);
        await storage.DeleteAsync(m.StorageKey, ct);
        return ApiResult<bool>.Success(true);
    }
}

// ===== The PDF (office only) =====

public interface ISiteVisitPdfGenerator
{
    /// <param name="forClient">The clean copy for the client: no staff notes (camera notes, Field Notes, the to-do list).</param>
    Task<byte[]> GenerateAsync(SiteVisit visit, CancellationToken ct, bool forClient = false);
}

public sealed record GetSiteVisitPdfQuery(Guid Id, bool ForClient = false) : IRequest<ApiResult<SiteVisitFile>>;

public sealed class GetSiteVisitPdfHandler(IApplicationDbContext db, ICurrentUser user, ISiteVisitPdfGenerator pdf)
    : IRequestHandler<GetSiteVisitPdfQuery, ApiResult<SiteVisitFile>>
{
    public async Task<ApiResult<SiteVisitFile>> Handle(GetSiteVisitPdfQuery r, CancellationToken ct)
    {
        // Every staff member may preview and download the report PDF (2026-12-21).
        if (!SiteVisitRules.CanRead(user)) return ApiResult<SiteVisitFile>.Failure("Site visit not found.");
        var v = await SiteVisitRules.LoadAsync(db, r.Id, ct);
        if (v is null) return ApiResult<SiteVisitFile>.Failure("Site visit not found.");
        var bytes = await pdf.GenerateAsync(v, ct, r.ForClient);
        var customer = string.Concat((v.CustomerName ?? "").Where(c => char.IsLetterOrDigit(c) || c == ' ')).Trim().Replace(' ', '-');
        return ApiResult<SiteVisitFile>.Success(new(new MemoryStream(bytes), "application/pdf",
            $"Site-Visit-Report-{v.Number}{(customer.Length > 0 ? "-" + customer : "")}{(r.ForClient ? "-Client" : "")}.pdf"));
    }
}

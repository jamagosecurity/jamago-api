using Jama.Application.Common.Models;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Application.SiteVisits;
using Jama.Domain.Entities;
using Jama.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Tests.SiteVisits;

/// <summary>Editing after submit, camera types and photo framing on site visit reports.</summary>
public class SiteVisitEditingTests
{
    private sealed class FakeUser(Guid id, string role) : ICurrentUser
    {
        public Guid UserId { get; } = id;
        public string DisplayName => "Test <test@example.test>";
        public string Role { get; } = role;
        public bool Has(string permission) => false;
        public bool IsSuperAdmin => false;
    }

    private static readonly Guid Maker = Guid.NewGuid();
    private static ICurrentUser MakerUser => new FakeUser(Maker, Roles.Technician);
    private static ICurrentUser OtherStaff => new FakeUser(Guid.NewGuid(), Roles.Staff);
    private static ICurrentUser Office => new FakeUser(Guid.NewGuid(), Roles.Admin);

    private static async Task<(ApplicationDbContext Db, SiteVisit Visit, SiteVisitArea Area, SiteVisitItem Camera, SiteVisitMedia Photo, SiteVisitMedia Voice)>
        Seed(string status = "Draft")
    {
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase($"sv-{Guid.NewGuid()}").Options);
        var v = new SiteVisit { Id = Guid.NewGuid(), Number = "SV-T-1", Status = status, CustomerName = "Test Site", CreatedById = Maker, CreatedByName = "Maker" };
        var area = new SiteVisitArea { Id = Guid.NewGuid(), SiteVisitId = v.Id, Name = "Ground" };
        var cam = new SiteVisitItem { Id = Guid.NewGuid(), SiteVisitId = v.Id, Section = "Camera", AreaId = area.Id, Name = "Gate", Kind = "Dome", Condition = "Good" };
        var photo = new SiteVisitMedia { Id = Guid.NewGuid(), SiteVisitId = v.Id, ItemId = cam.Id, Kind = "Photo", StorageKey = "p", ContentType = "image/jpeg", CreatedByName = "Maker" };
        var voice = new SiteVisitMedia { Id = Guid.NewGuid(), SiteVisitId = v.Id, ItemId = cam.Id, Kind = "Voice", StorageKey = "v", ContentType = "audio/mp4", CreatedByName = "Maker" };
        db.AddRange(v, area, cam, photo, voice);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return (db, v, area, cam, photo, voice);
    }

    [Fact]
    public void The_maker_can_edit_after_submitting_others_only_read()
    {
        var v = new SiteVisit { Status = SiteVisitRules.Submitted, CreatedById = Maker };
        Assert.True(SiteVisitRules.CanEdit(MakerUser, v));
        Assert.True(SiteVisitRules.CanEdit(Office, v));
        Assert.False(SiteVisitRules.CanEdit(OtherStaff, v));
    }

    [Fact]
    public async Task A_submitted_report_cannot_be_submitted_again()
    {
        var (db, v, _, _, _, _) = await Seed(SiteVisitRules.Submitted);
        var r = await new SetSiteVisitStatusHandler(db, MakerUser, TimeProvider.System).Handle(new SetSiteVisitStatusCommand(v.Id, true), default);
        Assert.False(r.Succeeded);
    }

    [Fact]
    public async Task The_maker_can_change_a_camera_after_submitting()
    {
        var (db, v, area, cam, _, _) = await Seed(SiteVisitRules.Submitted);
        var r = await new SaveSiteVisitItemHandler(db, MakerUser, TimeProvider.System).Handle(
            new SaveSiteVisitItemCommand { VisitId = v.Id, ItemId = cam.Id, Section = "Camera", AreaId = area.Id, Name = "Gate", Kind = "PTZ", Notes = "Recheck" }, default);
        Assert.True(r.Succeeded);
        Assert.Equal("PTZ", r.Data!.Kind);
        Assert.Equal("Recheck", r.Data.Notes);
    }

    [Theory]
    [InlineData("fisheye", "Fisheye")]
    [InlineData(" Turret ", "Turret")]
    [InlineData("Box", "Box")]
    [InlineData("  ANPR  ", "ANPR")]
    [InlineData("", null)]
    public async Task Camera_type_is_a_listed_type_or_written_in(string kind, string? expected)
    {
        var (db, v, area, cam, _, _) = await Seed();
        var r = await new SaveSiteVisitItemHandler(db, MakerUser, TimeProvider.System).Handle(
            new SaveSiteVisitItemCommand { VisitId = v.Id, ItemId = cam.Id, Section = "Camera", AreaId = area.Id, Kind = kind }, default);
        Assert.True(r.Succeeded);
        Assert.Equal(expected, r.Data!.Kind);
    }

    [Fact]
    public async Task A_written_in_camera_type_is_cut_to_40_characters()
    {
        var (db, v, area, cam, _, _) = await Seed();
        var r = await new SaveSiteVisitItemHandler(db, MakerUser, TimeProvider.System).Handle(
            new SaveSiteVisitItemCommand { VisitId = v.Id, ItemId = cam.Id, Section = "Camera", AreaId = area.Id, Kind = new string('x', 60) }, default);
        Assert.Equal(40, r.Data!.Kind!.Length);
    }

    [Fact]
    public async Task Photo_frame_is_saved_and_kept_inside_its_limits()
    {
        var (db, _, _, _, photo, _) = await Seed();
        var handler = new SetSiteVisitPhotoFrameHandler(db, MakerUser, TimeProvider.System);

        var r = await handler.Handle(new SetSiteVisitPhotoFrameCommand(photo.Id, 450, 9, -1, 2), default);
        Assert.True(r.Succeeded);
        Assert.Equal((90, 4d, 0d, 1d), (r.Data!.Rotation, r.Data.Zoom, r.Data.FocusX, r.Data.FocusY));

        r = await handler.Handle(new SetSiteVisitPhotoFrameCommand(photo.Id, -90, double.NaN, 0.5, 0.5), default);
        Assert.Equal((270, 1d), (r.Data!.Rotation, r.Data.Zoom));
    }

    [Fact]
    public async Task Resetting_a_photo_frame_clears_it()
    {
        var (db, _, _, _, photo, _) = await Seed();
        var handler = new SetSiteVisitPhotoFrameHandler(db, MakerUser, TimeProvider.System);
        await handler.Handle(new SetSiteVisitPhotoFrameCommand(photo.Id, 90, 2, 0.3, 0.3), default);
        await handler.Handle(new SetSiteVisitPhotoFrameCommand(photo.Id, 0, 1, 0.5, 0.5), default);

        var saved = await db.SiteVisitMedia.AsNoTracking().SingleAsync(m => m.Id == photo.Id);
        Assert.Equal((0, (double?)null, (double?)null, (double?)null), (saved.Rotation, saved.CropZoom, saved.CropX, saved.CropY));
    }

    [Fact]
    public async Task Only_a_photo_can_be_framed_and_only_by_someone_who_can_edit()
    {
        var (db, _, _, _, photo, voice) = await Seed();
        Assert.False((await new SetSiteVisitPhotoFrameHandler(db, MakerUser, TimeProvider.System)
            .Handle(new SetSiteVisitPhotoFrameCommand(voice.Id, 90, 1, 0.5, 0.5), default)).Succeeded);
        Assert.False((await new SetSiteVisitPhotoFrameHandler(db, OtherStaff, TimeProvider.System)
            .Handle(new SetSiteVisitPhotoFrameCommand(photo.Id, 90, 1, 0.5, 0.5), default)).Succeeded);
        Assert.True((await new SetSiteVisitPhotoFrameHandler(db, Office, TimeProvider.System)
            .Handle(new SetSiteVisitPhotoFrameCommand(photo.Id, 90, 1, 0.5, 0.5), default)).Succeeded);
    }

    // ===== The report's Note =====

    private static Task<ApiResult<SiteVisitDto>> UpdateNote(ApplicationDbContext db, Guid id, string? note) =>
        new UpdateSiteVisitHandler(db, MakerUser, TimeProvider.System)
            .Handle(new UpdateSiteVisitCommand { Id = id, CustomerName = "Test Site", ReportNote = note }, default);

    [Fact]
    public async Task A_new_report_shows_the_standard_note_points()
    {
        var (db, v, _, _, _, _) = await Seed();
        var r = await UpdateNote(db, v.Id, null);
        Assert.Equal(SiteVisitRules.DefaultReportNote, r.Data!.ReportNote);
        Assert.Equal(4, SiteVisitRules.ReportNotePoints(new SiteVisit()).Count);
    }

    [Fact]
    public async Task The_note_can_be_changed_left_alone_or_removed()
    {
        var (db, v, _, _, _, _) = await Seed();
        Assert.Equal("Point A\nPoint B", (await UpdateNote(db, v.Id, " Point A\r\nPoint B ")).Data!.ReportNote);
        Assert.Equal("Point A\nPoint B", (await UpdateNote(db, v.Id, null)).Data!.ReportNote); // other edits keep it
        var cleared = await UpdateNote(db, v.Id, "");
        Assert.Equal("", cleared.Data!.ReportNote);
        Assert.Empty(SiteVisitRules.ReportNotePoints(new SiteVisit { ReportNote = "" }));
    }

    [Fact]
    public void Note_points_drop_typed_bullets_and_blank_lines()
    {
        var points = SiteVisitRules.ReportNotePoints(new SiteVisit { ReportNote = "*  First\n\n- Second\n• Third\n   " });
        Assert.Equal(["First", "Second", "Third"], points);
    }

    // ===== Existing site / New site =====

    [Theory]
    [InlineData("new", "New")]
    [InlineData("Existing", "Existing")]
    [InlineData(null, "Existing")]
    [InlineData("whatever", "Existing")]
    public void Report_kind_is_existing_unless_new(string? kind, string expected) =>
        Assert.Equal(expected, SiteVisitRules.KindOf(kind));

    [Fact]
    public void A_new_site_starts_without_installed_item_rows()
    {
        var now = DateTime.UtcNow;
        Assert.Contains(SiteVisitRules.Starters(Guid.NewGuid(), now), i => i.Section == "Equipment");
        var fresh = SiteVisitRules.Starters(Guid.NewGuid(), now, SiteVisitRules.NewSite).ToList();
        Assert.DoesNotContain(fresh, i => i.Section == "Equipment");
        Assert.Contains(fresh, i => i.Section == "Material");
    }

    [Fact]
    public async Task The_list_keeps_existing_and_new_sites_apart()
    {
        var (db, _, _, _, _, _) = await Seed();
        db.Add(new SiteVisit { Id = Guid.NewGuid(), Number = "SV-T-2", Kind = SiteVisitRules.NewSite, CreatedById = Maker, CreatedByName = "Maker" });
        await db.SaveChangesAsync();
        var list = new GetSiteVisitsHandler(db, Office);
        Assert.Equal(["SV-T-2"], (await list.Handle(new GetSiteVisitsQuery(null, null, false, "New"), default)).Data!.Select(x => x.Number));
        Assert.Equal(["SV-T-1"], (await list.Handle(new GetSiteVisitsQuery(null, null, false, "Existing"), default)).Data!.Select(x => x.Number));
        Assert.Equal(2, (await list.Handle(new GetSiteVisitsQuery(null, null, false), default)).Data!.Count);
    }

    [Fact]
    public async Task Installed_items_take_the_dragged_order_and_others_cannot_reorder()
    {
        var (db, v, _, cam, _, _) = await Seed();
        var rows = new[] { "Rack", "NVR", "UPS" }.Select((n, k) => new SiteVisitItem
            { Id = Guid.NewGuid(), SiteVisitId = v.Id, Section = "Equipment", Name = n, SortOrder = (k + 1) * 10 }).ToList();
        db.AddRange(rows);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var handler = new ReorderSiteVisitItemsHandler(db, MakerUser, TimeProvider.System);
        var ok = await handler.Handle(new ReorderSiteVisitItemsCommand(v.Id, [rows[2].Id, rows[0].Id]), default);
        Assert.True(ok.Succeeded);
        var order = await db.SiteVisitItems.Where(i => i.Section == "Equipment").OrderBy(i => i.SortOrder).Select(i => i.Name).ToListAsync();
        Assert.Equal(["UPS", "Rack", "NVR"], order); // listed first, the rest after in its old order

        Assert.False((await handler.Handle(new ReorderSiteVisitItemsCommand(v.Id, [rows[0].Id, cam.Id]), default)).Succeeded);
        Assert.False((await handler.Handle(new ReorderSiteVisitItemsCommand(v.Id, []), default)).Succeeded);
        Assert.False((await new ReorderSiteVisitItemsHandler(db, OtherStaff, TimeProvider.System)
            .Handle(new ReorderSiteVisitItemsCommand(v.Id, [rows[1].Id]), default)).Succeeded);
    }
}

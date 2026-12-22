using System.Globalization;
using Jama.Application.Common.Interfaces;
using Jama.Application.SiteVisits;
using Jama.Domain.Entities;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SixLabors.ImageSharp.Processing;

namespace Jama.Infrastructure.Documents;

/// <summary>
/// The Site Visit Report, filled in: the company's own four-page form (survey, installed items and stock,
/// requirements and notes) with the technician's photos in the boxes and his answers ticked. Office use only.
/// </summary>
internal sealed class SiteVisitPdfGenerator(IFileStorage storage) : ISiteVisitPdfGenerator
{
    // The form's palette.
    private const string Navy = "213F78";
    private const string NavyDeep = "1A3263";
    private const string Blue = "4472C4";
    private const string BlueSoft = "EEF2FA";
    private const string Orange = "F39A2B";
    private const string Line = "C9D5EA";
    private const string Label = "5B6B82";
    private const string Ink = "1C2B45";
    private const string Good = "1E9E62";
    private const string Fair = "D98A12";
    private const string Bad = "D33A3A";

    private const string TickSvg = "<svg viewBox='0 0 24 24' xmlns='http://www.w3.org/2000/svg'><path d='M5 12.5l4.2 4.2L19 7' fill='none' stroke='#ffffff' stroke-width='3.2' stroke-linecap='round' stroke-linejoin='round'/></svg>";
    private const string CameraSvg = "<svg viewBox='0 0 24 24' xmlns='http://www.w3.org/2000/svg'><path d='M4 8h3l1.6-2h6.8L17 8h3v11H4z' fill='none' stroke='#9fb0cf' stroke-width='1.4'/><circle cx='12' cy='13.5' r='3.4' fill='none' stroke='#9fb0cf' stroke-width='1.4'/></svg>";

    public async Task<byte[]> GenerateAsync(SiteVisit visit, CancellationToken ct, bool forClient = false)
    {
        // Photos and signatures, read once. One that cannot be decoded is left out rather than failing the report.
        var images = new Dictionary<Guid, Image>();
        // Square, centre-cropped copies for the photo pages (3 x 3 per page).
        var squares = new Dictionary<Guid, Image>();
        foreach (var m in visit.Media.Where(m => m.Kind is "Photo" or "Signature"))
        {
            await using var stream = await storage.OpenReadAsync(m.StorageKey, ct);
            if (stream is null) continue;
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            var bytes = buffer.ToArray();
            try { images[m.Id] = Image.FromBinaryData(bytes); }
            catch (Exception) { /* unreadable image: the box shows "No photo" */ }
            if (m.Kind == "Photo" && images.ContainsKey(m.Id))
            {
                try { squares[m.Id] = Image.FromBinaryData(SquareJpeg(bytes, m)); }
                catch (Exception) { /* falls back to the whole photo, fitted */ }
            }
        }

        DocumentFonts.EnsureRegistered();
        var model = new Model(visit, images, squares, forClient);
        return Document.Create(doc =>
        {
            // Page 1: the cover — the title, the client and the company. No photos on it.
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(0);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontSize(8.5f).FontColor(Ink).FontFamily(DocumentFonts.BrandText));
                page.Content().Element(c => CoverPage(c, model));
            });
            if (!model.HasBody) return;

            // From page 2: the report itself.
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(0);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontSize(8.5f).FontColor(Ink).FontFamily(DocumentFonts.BrandText));
                page.Header().Element(c => RunningHeader(c, model));
                page.Content().PaddingHorizontal(32).PaddingTop(6).Column(col =>
                {
                    col.Spacing(14);
                    // EnsureSpace keeps a section title from sitting alone at the foot of a page.
                    // Only what was filled in is printed; the sections are numbered in the order they appear.
                    if (model.Shows("cameras")) col.Item().EnsureSpace(130).Element(c => CameraSection(c, model));
                    if (model.Shows("equipment")) col.Item().EnsureSpace(130).Element(c => EquipmentSection(c, model));
                    if (model.Shows("stock")) col.Item().EnsureSpace(130).Element(c => StockSection(c, model));
                    if (model.Shows("materials")) col.Item().EnsureSpace(130).Element(c => MaterialSection(c, model));
                    if (model.Shows("manpower")) col.Item().EnsureSpace(130).Element(c => ManpowerSection(c, model));
                    if (model.Shows("photos"))
                        col.Item().Column(ph =>
                        {
                            // The photo pages start on a fresh page, unless they are the first thing in the report.
                            // Break and section share one item, so no gap is left at the top of the new page.
                            if (model.Num("photos") > 1) ph.Item().PageBreak();
                            ph.Item().Element(c => PhotoRecord(c, model));
                        });
                    // The report closes the way the form on the phone does: the notes, then the signatures last.
                    if (model.Shows("notes")) col.Item().EnsureSpace(130).Element(c => NotesSection(c, model));
                    if (model.Shows("fieldnotes")) col.Item().EnsureSpace(130).Element(c => FieldNotesSection(c, model));
                    if (model.Shows("sign"))
                        col.Item().ShowEntire().Element(c => Sectioned(c, model.Num("sign"), "Sign-off", "Engineer / technician and customer",
                            sign => sign.Item().Element(x => SignOff(x, model))));
                });
                page.Footer().PaddingHorizontal(32).PaddingBottom(8).Column(f =>
                {
                    f.Item().LineHorizontal(0.8f).LineColor(Line);
                    f.Item().PaddingTop(4).Row(r =>
                    {
                        r.RelativeItem().Text(t =>
                        {
                            t.Span("Jama Go Security Equipment").Bold().FontColor(Navy).FontSize(7.5f);
                            t.Span($" · Site Visit Report · {visit.Number}").FontColor(Label).FontSize(7.5f);
                        });
                        r.AutoItem().Text(t =>
                        {
                            t.DefaultTextStyle(x => x.FontSize(7.5f).FontColor(Label));
                            t.Span("Page ");
                            t.CurrentPageNumber();
                            t.Span(" of ");
                            t.TotalPages();
                        });
                    });
                });
            });
        }).GeneratePdf();
    }

    /// <summary>Centre crop to a width/height ratio, turned upright, at most <paramref name="maxWidth"/> px wide, JPEG.</summary>
    private static byte[] CropJpeg(byte[] data, float ratio, int maxWidth)
    {
        using var img = SixLabors.ImageSharp.Image.Load(data);
        img.Mutate(x => x.AutoOrient());
        var (w, h) = (img.Width, img.Height);
        var (cw, ch) = w / (float)h > ratio ? ((int)MathF.Round(h * ratio), h) : (w, (int)MathF.Round(w / ratio));
        img.Mutate(x => x.Crop(new SixLabors.ImageSharp.Rectangle((w - cw) / 2, (h - ch) / 2, cw, ch)));
        if (cw > maxWidth) img.Mutate(x => x.Resize(maxWidth, (int)MathF.Round(maxWidth / ratio)));
        using var outStream = new MemoryStream();
        img.Save(outStream, new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder { Quality = 84 });
        return outStream.ToArray();
    }

    /// <summary>
    /// A 900 px square, so every tile on the photo pages is the same size: the middle of the photo, or the part
    /// picked with "Adjust" on the phone — turned, zoomed and moved (the same maths as the screen's preview).
    /// </summary>
    private static byte[] SquareJpeg(byte[] data, SiteVisitMedia m)
    {
        if (m.Rotation == 0 && m.CropZoom is null) return CropJpeg(data, 1f, 900);
        using var img = SixLabors.ImageSharp.Image.Load(data);
        img.Mutate(x => x.AutoOrient());
        if (m.Rotation is 90 or 180 or 270) img.Mutate(x => x.Rotate(m.Rotation));
        var (w, h) = (img.Width, img.Height);
        var side = Math.Max(1, (int)Math.Round(Math.Min(w, h) / Math.Clamp(m.CropZoom ?? 1, 1, 4)));
        var left = (int)Math.Round(Math.Clamp((m.CropX ?? 0.5) * w - side / 2.0, 0, w - side));
        var top = (int)Math.Round(Math.Clamp((m.CropY ?? 0.5) * h - side / 2.0, 0, h - side));
        img.Mutate(x => x.Crop(new SixLabors.ImageSharp.Rectangle(left, top, side, side)));
        if (side > 900) img.Mutate(x => x.Resize(900, 900));
        using var outStream = new MemoryStream();
        img.Save(outStream, new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder { Quality = 84 });
        return outStream.ToArray();
    }

    private sealed class Model(SiteVisit v, Dictionary<Guid, Image> images, Dictionary<Guid, Image> squares, bool forClient = false)
    {
        public SiteVisit Visit { get; } = v;
        public Dictionary<Guid, Image> Images { get; } = images;
        public Dictionary<Guid, Image> Squares { get; } = squares;

        /// <summary>Anything to print after the cover.</summary>
        /// <summary>The clean copy for the client: no camera notes, Field Notes or to-do list.</summary>
        public bool ForClient { get; } = forClient;
        public bool HasBody => Numbers().Count > 0;

        /// <summary>The count tiles on the cover; a count of nought is left off.</summary>
        public List<(string Icon, int Value, string Label, string Color)> CoverStats()
        {
            var cameras = Items("Camera");
            var floors = Areas.Count(a => Visit.Items.Any(i => i.AreaId == a.Id));
            var photos = Visit.Media.Count(x => x.Kind == "Photo");
            var faulty = cameras.Count(x => x.Condition == "Faulty");
            return new List<(string Icon, int Value, string Label, string Color)>
            {
                (CamIcon, cameras.Count, cameras.Count == 1 ? "CAMERA" : "CAMERAS", Blue),
                (FloorsIcon, floors, floors == 1 ? "FLOOR" : "FLOORS", Blue),
                (PhotosIcon, photos, photos == 1 ? "PHOTO" : "PHOTOS", Blue),
                (AlertIcon, faulty, "FAULTY", Orange),
            }.Where(s => s.Value > 0).ToList();
        }

        /// <summary>The "Prepared for" card: the client's name, then only the details that were filled in.</summary>
        public (string? Title, List<(string Icon, string Label, string Text, string? Link)> Rows) ClientCard()
        {
            var v = Visit;
            static string? F(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
            var title = F(v.CustomerName) ?? F(v.ContactPerson);
            var rows = new List<(string Icon, string Label, string Text, string? Link)>();
            if (F(v.CustomerName) is not null && F(v.ContactPerson) is { } person) rows.Add((PersonIcon, "CONTACT PERSON", person, null));
            if (F(v.Phone) is { } phone) rows.Add((PhoneIcon, "PHONE", phone, null));
            if (F(v.Email) is { } email) rows.Add((MailIcon, "EMAIL", email, $"mailto:{email}"));
            if (F(v.SiteAddress) is { } address) rows.Add((PinIcon, "SITE ADDRESS", address, null));
            if (F(v.BuildingFloor) is { } building) rows.Add((BuildingIcon, "BUILDING / FLOOR", building, null));
            if (F(v.MapPin) is { } pin)
                rows.Add(pin.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? (MapIcon, "LOCATION", "Open in Google Maps", pin)
                    : (MapIcon, "LOCATION", pin, null));
            else if (v.Latitude is double lat && v.Longitude is double lng)
            {
                var at = string.Create(CultureInfo.InvariantCulture, $"{lat:0.000000}, {lng:0.000000}");
                rows.Add((MapIcon, "LOCATION", at, $"https://maps.google.com/?q={at.Replace(" ", "", StringComparison.Ordinal)}"));
            }
            if (title is null && rows.Count > 0) title = "Customer";
            return (title, rows);
        }

        /// <summary>A row someone actually filled in — a preset name on its own (e.g. "NVR") is not.</summary>
        public bool Filled(SiteVisitItem i) =>
            (i.Quantity ?? 0) > 0 || (i.Days ?? 0) > 0 || !string.IsNullOrWhiteSpace(i.Condition)
            || !string.IsNullOrWhiteSpace(i.BrandModel) || !string.IsNullOrWhiteSpace(i.Spec)
            || !string.IsNullOrWhiteSpace(i.Remarks) || !string.IsNullOrWhiteSpace(i.StoredAt)
            || !string.IsNullOrWhiteSpace(i.Notes) || Visit.Media.Any(x => x.ItemId == i.Id && x.Kind == "Photo");
        public List<SiteVisitItem> FilledItems(string section) => Items(section).Where(Filled).ToList();

        private Dictionary<string, int>? numbers;
        /// <summary>Section number among the sections that are printed.</summary>
        public int Num(string key) => Numbers().GetValueOrDefault(key);
        public bool Shows(string key) => Numbers().ContainsKey(key);
        private Dictionary<string, int> Numbers()
        {
            if (numbers is not null) return numbers;
            var v = Visit;
            var has = new (string Key, bool On)[]
            {
                ("cameras", Items("Camera").Count > 0),
                ("equipment", FilledItems("Equipment").Count > 0),
                ("stock", Items("Stock").Any(i => Filled(i) || !string.IsNullOrWhiteSpace(i.Name))),
                ("materials", FilledItems("Material").Count > 0),
                ("manpower", FilledItems("Manpower").Count > 0),
                ("photos", v.Items.Any(i => Photos(i).Count > 0)),
                // Staff notes stay out of the client's copy.
                ("notes", !ForClient && SiteVisitRules.ReadNotes(v.NotesJson).Any(n => !string.IsNullOrWhiteSpace(n.Text))),
                ("fieldnotes", !ForClient && v.Items.Any(HasFieldNotes)),
                ("sign", HasSignOff),
            };
            var n = 0;
            numbers = has.Where(x => x.On).ToDictionary(x => x.Key, _ => ++n);
            return numbers;
        }

        public bool HasSignOff =>
            !string.IsNullOrWhiteSpace(Visit.EngineerName) || !string.IsNullOrWhiteSpace(Visit.CustomerRepName)
            || Visit.Media.Any(x => x.Kind == "Signature");
        public List<SiteVisitItem> Items(string section) =>
            Visit.Items.Where(i => i.Section == section).OrderBy(i => i.SortOrder).ThenBy(i => i.CreatedAt).ToList();
        public Image? FirstPhoto(SiteVisitItem item) =>
            Visit.Media.Where(m => m.ItemId == item.Id && m.Kind == "Photo").OrderBy(m => m.CreatedAt)
                .Select(m => Squares.GetValueOrDefault(m.Id) ?? Images.GetValueOrDefault(m.Id)).FirstOrDefault(i => i is not null);
        public int PhotoCount(SiteVisitItem item) => Visit.Media.Count(m => m.ItemId == item.Id && m.Kind == "Photo");
        public List<(SiteVisitMedia Media, Image Image)> Photos(SiteVisitItem item) =>
            Visit.Media.Where(m => m.ItemId == item.Id && m.Kind == "Photo").OrderBy(m => m.CreatedAt)
                .Where(m => Images.ContainsKey(m.Id)).Select(m => (m, Images[m.Id])).ToList();

        public List<SiteVisitArea> Areas { get; } = v.Areas.OrderBy(a => a.SortOrder).ThenBy(a => a.CreatedAt).ToList();

        /// <summary>CAM 01, 02… numbered floor by floor; every other row gets its section's short tag.</summary>
        public Dictionary<Guid, string> Refs { get; } = BuildRefs(v);

        private static Dictionary<Guid, string> BuildRefs(SiteVisit v)
        {
            var refs = new Dictionary<Guid, string>();
            var n = 0;
            foreach (var a in v.Areas.OrderBy(a => a.SortOrder).ThenBy(a => a.CreatedAt))
                foreach (var c in v.Items.Where(i => i.Section == "Camera" && i.AreaId == a.Id).OrderBy(i => i.SortOrder).ThenBy(i => i.CreatedAt))
                    refs[c.Id] = $"CAM {++n:00}";
            foreach (var (section, tag) in new[] { ("Equipment", "ITEM"), ("Stock", "STOCK"), ("Material", "MAT"), ("Manpower", "MAN") })
            {
                var k = 0;
                foreach (var i in v.Items.Where(i => i.Section == section).OrderBy(i => i.SortOrder).ThenBy(i => i.CreatedAt))
                    refs[i.Id] = $"{tag} {++k}";
            }
            return refs;
        }

        public string Where(SiteVisitItem item)
        {
            var floor = Areas.FirstOrDefault(a => a.Id == item.AreaId)?.Name;
            return string.Join(" · ", new[] { floor, item.Name }.Where(x => !string.IsNullOrWhiteSpace(x)));
        }

        public bool HasFieldNotes(SiteVisitItem item) =>
            !string.IsNullOrWhiteSpace(item.Notes);
        public Image? Signature(string role) =>
            Visit.Media.Where(m => m.Kind == "Signature" && m.Role == role).OrderByDescending(m => m.CreatedAt)
                .Select(m => Squares.GetValueOrDefault(m.Id) ?? Images.GetValueOrDefault(m.Id)).FirstOrDefault(i => i is not null);
    }

    // ===== Headers =====

    // ===== Cover =====

    private const float CoverPad = 44;
    private const float HeroHeight = 366;
    private const float TileOverlap = 38;
    private static readonly float PageWidth = PageSizes.A4.Width;

    private const string PersonIcon = "<circle cx='12' cy='8' r='4'/><path d='M4 21c0-4.4 3.6-7 8-7s8 2.6 8 7'/>";
    private const string PhoneIcon = "<path d='M5 3h4l2 5-2.5 1.5a11 11 0 0 0 6 6L16 13l5 2v4a2 2 0 0 1-2 2A17 17 0 0 1 3 5a2 2 0 0 1 2-2z'/>";
    private const string MailIcon = "<rect x='3' y='5' width='18' height='14' rx='2'/><path d='M3 7l9 6 9-6'/>";
    private const string PinIcon = "<path d='M12 21s-7-6.2-7-11a7 7 0 0 1 14 0c0 4.8-7 11-7 11z'/><circle cx='12' cy='10' r='2.5'/>";
    private const string BuildingIcon = "<rect x='5' y='3' width='14' height='18' rx='1.5'/><path d='M9 7h1M14 7h1M9 11h1M14 11h1M9 15h1M14 15h1'/>";
    private const string GlobeIcon = "<circle cx='12' cy='12' r='9'/><path d='M3 12h18M12 3c2.5 2.6 3.8 5.6 3.8 9s-1.3 6.4-3.8 9c-2.5-2.6-3.8-5.6-3.8-9S9.5 5.6 12 3z'/>";
    private const string MapIcon = "<path d='M9 4L3 6v14l6-2 6 2 6-2V4l-6 2z'/><path d='M9 4v14M15 6v14'/>";
    private const string CamIcon = "<path d='M3 8h3l2-3h8l2 3h3v11H3z'/><circle cx='12' cy='13' r='3.5'/>";
    private const string FloorsIcon = "<path d='M12 3l9 5-9 5-9-5z'/><path d='M3 13l9 5 9-5'/>";
    private const string PhotosIcon = "<rect x='3' y='4' width='18' height='16' rx='2'/><circle cx='9' cy='10' r='2'/><path d='M21 16l-5-5-9 9'/>";
    private const string AlertIcon = "<path d='M12 3l10 18H2z'/><path d='M12 10v4.5M12 17.5v.5'/>";

    private static string Icon(string body, string color) =>
        $"<svg viewBox='0 0 24 24' xmlns='http://www.w3.org/2000/svg'><g fill='none' stroke='#{color}' stroke-width='2' stroke-linecap='round' stroke-linejoin='round'>{body}</g></svg>";

    /// <summary>The company's own details, for the "Prepared by" card.</summary>
    private static readonly (string Icon, string Label, string Text, string? Link)[] CompanyRows =
    [
        (PinIcon, "ADDRESS", $"{BoqPdfGenerator.CompanyAddress}, {BoqPdfGenerator.CompanyCity}", null),
        (PhoneIcon, "PHONE", $"{BoqPdfGenerator.CompanyPhone1}\n{BoqPdfGenerator.CompanyPhone3}", null),
        (MailIcon, "EMAIL", BoqPdfGenerator.CompanyEmail, $"mailto:{BoqPdfGenerator.CompanyEmail}"),
        (GlobeIcon, "WEBSITE", BoqPdfGenerator.CompanyWebsite, "https://jamago.qa"),
    ];

    /// <summary>
    /// The "GO" of the logo as a faint white brand mark for the navy cover — cut from the logo itself,
    /// so it is always the real mark. Null if the logo ever changes shape.
    /// </summary>
    private static readonly Image? GoMark = BuildGoMark();

    private static Image? BuildGoMark()
    {
        try
        {
            using var img = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(DocumentLook.Logo);
            if (img.Width != 1600 || img.Height != 478) return null;
            img.Mutate(x => x.Crop(new SixLabors.ImageSharp.Rectangle(1153, 46, 417, 250)));
            img.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                    foreach (ref var p in rows.GetRowSpan(y))
                        p = new SixLabors.ImageSharp.PixelFormats.Rgba32(255, 255, 255, (byte)(p.A * 0.075f));
            });
            using var png = new MemoryStream();
            img.Save(png, new SixLabors.ImageSharp.Formats.Png.PngEncoder());
            return Image.FromBinaryData(png.ToArray());
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Deep navy, darker at the top left, with a soft blue light from the top right.</summary>
    private static string HeroSvg(float w, float h)
    {
        static string N(float x) => x.ToString("0.##", CultureInfo.InvariantCulture);
        return $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 {N(w)} {N(h)}'>"
            + "<defs><linearGradient id='g' x1='0' y1='0' x2='1' y2='1'>"
            + "<stop offset='0' stop-color='#0E2249'/><stop offset='1' stop-color='#1D3F7C'/></linearGradient>"
            + $"<radialGradient id='b' gradientUnits='userSpaceOnUse' cx='{N(w - 40)}' cy='0' r='360'>"
            + "<stop offset='0' stop-color='#3D80DA' stop-opacity='0.5'/><stop offset='1' stop-color='#3D80DA' stop-opacity='0'/></radialGradient></defs>"
            + $"<rect width='{N(w)}' height='{N(h)}' fill='url(#g)'/>"
            + $"<rect width='{N(w)}' height='{N(h)}' fill='url(#b)'/></svg>";
    }

    private static string? FirstFilled(params string?[] values) =>
        values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();

    /// <summary>
    /// Page 1. The title on deep navy with the faint GO mark, the counts sitting across the navy's edge,
    /// then who the report is for and who it is from. Only what was filled in is printed.
    /// </summary>
    private static void CoverPage(IContainer c, Model m)
    {
        var v = m.Visit;
        var stats = m.CoverStats();
        var navyBelow = stats.Count > 0 ? TileOverlap : 0;
        var client = FirstFilled(v.CustomerName, v.ContactPerson);
        var meta = new (string Label, string? Value)[]
        {
            ("REPORT NO.", v.Number),
            ("VISIT DATE", v.VisitDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)),
            ("VISITED BY", FirstFilled(v.EngineerName, SiteVisitRules.PersonName(v.CreatedByName))),
        }.Where(x => !string.IsNullOrWhiteSpace(x.Value)).ToList();

        c.Column(col =>
        {
            col.Item().Height(HeroHeight).Layers(l =>
            {
                l.Layer().Unconstrained().Width(PageWidth).Height(HeroHeight + navyBelow).Svg(HeroSvg(PageWidth, HeroHeight + navyBelow));
                if (GoMark is not null)
                    l.Layer().Unconstrained().TranslateX(PageWidth - 268).TranslateY(118).Width(400).Image(GoMark).FitWidth();
                l.PrimaryLayer().PaddingHorizontal(CoverPad).PaddingTop(40).PaddingBottom(36).Column(h =>
                {
                    h.Item().Row(r =>
                    {
                        r.ConstantItem(150).Height(45).AlignLeft().AlignMiddle().Image(DocumentLook.Logo).FitArea();
                        r.RelativeItem();
                        foreach (var (label, value) in meta)
                            r.AutoItem().PaddingLeft(26).AlignMiddle().Column(x =>
                            {
                                x.Item().Text(label).FontSize(6.6f).SemiBold().FontColor("8EA9D8").LetterSpacing(0.18f);
                                x.Item().PaddingTop(4).Text(value!).FontFamily(DocumentFonts.BrandHead).FontSize(10.5f).SemiBold().FontColor(Colors.White);
                            });
                    });
                    h.Item().Extend().AlignBottom().Column(t =>
                    {
                        t.Item().Text("CCTV SURVEY & ASSESSMENT").FontSize(8.5f).SemiBold().FontColor(Orange).LetterSpacing(0.3f);
                        t.Item().PaddingTop(10).Text(x =>
                        {
                            x.DefaultTextStyle(s => s.FontFamily(DocumentFonts.BrandHead).FontSize(52).ExtraBold().FontColor(Colors.White).LineHeight(1.02f));
                            x.Line("Site Visit");
                            x.Span("Report");
                        });
                        if (client is not null)
                            t.Item().PaddingTop(16).Text(client).FontFamily(DocumentFonts.BrandHead).FontSize(19).SemiBold().FontColor("A9C9F5").ClampLines(2);
                        if (FirstFilled(v.SiteAddress) is { } address)
                            t.Item().PaddingTop(5).Text(address).FontSize(10).FontColor("C2D2EC").ClampLines(1);
                    });
                });
            });
            if (stats.Count > 0)
                col.Item().PaddingHorizontal(CoverPad).Element(x => StatTiles(x, stats));
            col.Item().PaddingHorizontal(CoverPad).PaddingTop(stats.Count > 0 ? 26 : 30).Element(x => PartyCards(x, m));
            col.Item().Extend().AlignBottom().PaddingBottom(28).AlignCenter()
                .Text("Your security is our concern").Italic().Medium().FontSize(10.5f).FontColor(Orange);
        });
    }

    private static void StatTiles(IContainer c, List<(string Icon, int Value, string Label, string Color)> stats) => c.Row(r =>
    {
        r.Spacing(12);
        foreach (var s in stats)
            r.RelativeItem().Height(TileOverlap * 2).Background(Colors.White).CornerRadius(14)
                .Shadow(new BoxShadowStyle { Color = "#260E2147", Blur = 14, OffsetY = 5 })
                .PaddingHorizontal(14).AlignMiddle().Row(t =>
                {
                    t.ConstantItem(34).Height(34).Background(s.Color == Orange ? "FDEEDB" : "E8EFFB").CornerRadius(10)
                        .Padding(8).Svg(Icon(s.Icon, s.Color));
                    t.RelativeItem().PaddingLeft(11).AlignMiddle().Column(x =>
                    {
                        x.Item().Text(s.Value.ToString(CultureInfo.InvariantCulture))
                            .FontFamily(DocumentFonts.BrandHead).FontSize(21).ExtraBold().FontColor(NavyDeep).LineHeight(1);
                        x.Item().PaddingTop(3).Text(s.Label).FontSize(6.8f).SemiBold().FontColor(Label).LetterSpacing(0.14f);
                    });
                });
    });

    /// <summary>"Prepared for" (the client, light) beside "Prepared by" (Jama Go, navy); every line labelled.</summary>
    private static void PartyCards(IContainer c, Model m) => c.Row(r =>
    {
        r.Spacing(14);
        var (title, rows) = m.ClientCard();
        if (title is not null)
            r.RelativeItem().Background("F2F6FC").Border(0.8f).BorderColor("DDE6F4").CornerRadius(16).Padding(22).Column(col =>
            {
                col.Item().Text("PREPARED FOR").FontSize(7.2f).SemiBold().FontColor(Orange).LetterSpacing(0.24f);
                col.Item().PaddingTop(7).Text(title).FontFamily(DocumentFonts.BrandHead).FontSize(16.5f).Bold().FontColor(NavyDeep).ClampLines(2);
                if (rows.Count > 0)
                    col.Item().PaddingTop(14).Column(list =>
                    {
                        list.Spacing(9);
                        foreach (var row in rows) list.Item().Element(x => InfoRow(x, row, Blue, Colors.White, Label, Ink));
                    });
            });
        r.RelativeItem().Background(NavyDeep).CornerRadius(16).Padding(22).Column(col =>
        {
            col.Item().Text("PREPARED BY").FontSize(7.2f).SemiBold().FontColor(Orange).LetterSpacing(0.24f);
            col.Item().PaddingTop(7).Text(BoqPdfGenerator.CompanyName).FontFamily(DocumentFonts.BrandHead).FontSize(16.5f).Bold().FontColor(Colors.White);
            col.Item().PaddingTop(14).Column(list =>
            {
                list.Spacing(9);
                foreach (var row in CompanyRows) list.Item().Element(x => InfoRow(x, row, Orange, "#1CFFFFFF", "8EA9D8", Colors.White));
            });
        });
    });

    /// <summary>One labelled line of a card: an icon chip, a small label, and the value under it.</summary>
    private static void InfoRow(IContainer c, (string Icon, string Label, string Text, string? Link) row,
        string iconColor, string chipColor, string labelColor, string textColor) => c.Row(r =>
    {
        r.ConstantItem(25).Height(25).Background(chipColor).CornerRadius(7).Padding(6.5f).Svg(Icon(row.Icon, iconColor));
        var text = r.RelativeItem().PaddingLeft(10);
        if (row.Link is not null) text = text.Hyperlink(row.Link);
        text.Column(x =>
        {
            x.Item().Text(row.Label).FontSize(6.4f).SemiBold().FontColor(labelColor).LetterSpacing(0.16f);
            x.Item().PaddingTop(2).Text(row.Text).FontSize(9.6f).Medium().FontColor(textColor).ClampLines(3);
        });
    });

    private static void RunningHeader(IContainer c, Model m) => c.Column(col =>
    {
        col.Item().PaddingHorizontal(32).PaddingTop(7).PaddingBottom(4).Row(row =>
        {
            row.ConstantItem(80).Height(24).AlignLeft().AlignMiddle().Image(DocumentLook.Logo).FitArea();
            row.RelativeItem().AlignRight().Column(t =>
            {
                t.Item().AlignRight().Text("SITE VISIT REPORT").FontFamily(DocumentFonts.BrandHead).FontSize(10.5f).ExtraBold().FontColor(Navy);
                t.Item().AlignRight().Text(x =>
                {
                    x.Span("Report No.  ").FontSize(7.5f).FontColor(Label);
                    x.Span(m.Visit.Number).FontSize(7.5f).Bold().FontColor(Ink);
                });
            });
        });
        col.Item().Height(2.5f).Background(Navy);
        col.Item().Height(1.5f).Background(Orange);
    });

    // ===== Pieces =====

    /// <summary>
    /// A section: a big navy banner where it starts, and a slim "continued" heading on every further page it runs onto,
    /// so no page starts without saying what it is.
    /// </summary>
    private static void Sectioned(IContainer c, int number, string title, string? aside, Action<ColumnDescriptor> body) =>
        c.Decoration(d =>
        {
            d.Before().Column(h =>
            {
                h.Item().ShowOnce().Element(x => SectionBanner(x, number, title, aside));
                h.Item().SkipOnce().Element(x => SectionContinued(x, number, title));
            });
            d.Content().Column(body);
        });

    private static void SectionBanner(IContainer c, int number, string title, string? aside) =>
        c.PaddingBottom(6).Background(NavyDeep).CornerRadius(10).PaddingVertical(6).PaddingHorizontal(16)
            .AlignCenter().Row(row =>
            {
                row.AutoItem().Width(24).Height(24).Background(Orange).CornerRadius(12).AlignCenter().AlignMiddle()
                    .Text(number.ToString(CultureInfo.InvariantCulture)).FontFamily(DocumentFonts.BrandHead).FontSize(11.5f).ExtraBold().FontColor(Colors.White);
                row.AutoItem().PaddingLeft(10).AlignMiddle().Text(title).FontFamily(DocumentFonts.BrandHead).FontSize(15).ExtraBold().FontColor(Colors.White);
                if (aside is not null)
                    row.AutoItem().PaddingLeft(10).AlignMiddle().Text($"·  {aside}").FontSize(8).FontColor("BFD0EC");
            });

    private static void SectionContinued(IContainer c, int number, string title) =>
        c.PaddingBottom(5).AlignCenter().Row(row =>
        {
            row.AutoItem().Width(18).Height(18).Background(NavyDeep).CornerRadius(9).AlignCenter().AlignMiddle()
                .Text(number.ToString(CultureInfo.InvariantCulture)).FontSize(8.5f).Bold().FontColor(Colors.White);
            row.AutoItem().PaddingLeft(8).AlignMiddle().Text(t =>
            {
                t.Span(title).FontFamily(DocumentFonts.BrandHead).FontSize(11).Bold().FontColor(Navy);
                t.Span("  ·  continued").FontSize(8.5f).FontColor(Label);
            });
        });

    private static void Field(IContainer c, string label, string? value) => c.Row(row =>
    {
        row.AutoItem().AlignBottom().PaddingRight(6).Text(label).FontSize(8).SemiBold().FontColor(Label);
        row.RelativeItem().BorderBottom(0.8f).BorderColor("A9B9D6").PaddingBottom(1).AlignBottom()
            .Text(string.IsNullOrWhiteSpace(value) ? " " : value.Trim()).FontSize(8.5f).FontColor(Ink);
    });

    private static void Check(IContainer c, string label, bool on, string color = Blue) => c.Row(row =>
    {
        var box = row.AutoItem().AlignMiddle().Width(8.5f).Height(8.5f).Border(0.8f).BorderColor(on ? color : "8C9AB3").CornerRadius(1.5f);
        if (on) box.Background(color).Padding(0.6f).Svg(TickSvg);
        var text = row.AutoItem().AlignMiddle().PaddingLeft(3).PaddingRight(6).Text(label).FontSize(7.5f).FontColor(on ? Ink : Label);
        if (on) text.Bold();
    });

    private static void Conditions(IContainer c, string? condition) => c.Row(row =>
    {
        row.AutoItem().Element(x => Check(x, "Good", condition == "Good", Good));
        row.AutoItem().Element(x => Check(x, "Fair", condition == "Fair", Fair));
        row.AutoItem().Element(x => Check(x, "Faulty", condition == "Faulty", Bad));
    });

    private static string ConditionColor(string? condition) => condition switch
    {
        "Good" => Good,
        "Faulty" => "C0392B",
        _ => Orange,
    };

    /// <summary>A camera: the photo tile with type · condition · model under it.</summary>
    private static void CameraTile(IContainer c, Model m, SiteVisitItem cam) =>
        PhotoTile(c, m, cam, m.Refs.GetValueOrDefault(cam.Id, ""), Blue,
            [(cam.Kind, Ink, true), (cam.Condition, ConditionColor(cam.Condition), true)],
            m.Where(cam),
            [(cam.BrandModel, null, false)],
            m.ForClient ? null : cam.Notes);

    /// <summary>
    /// The one photo tile used everywhere, the same as the Photo Record so 9 fit on a page: the square photo,
    /// its label and name, then one small line of details. Notes are printed in full under Field notes.
    /// </summary>
    /// <summary>A square photo card: the photo, then its caption.</summary>
    private static void PhotoTile(IContainer c, Model m, SiteVisitItem item, string pill, string pillColor,
        IReadOnlyList<(string? Text, string? Color, bool Bold)> facts, string? title,
        IReadOnlyList<(string? Text, string? Color, bool Bold)> details, string? note = null) =>
        c.Border(0.8f).BorderColor(Line).CornerRadius(6).Column(card =>
        {
            var photo = m.FirstPhoto(item);
            card.Item().AspectRatio(1).Background(BlueSoft).AlignCenter().AlignMiddle().Element(x =>
            {
                if (photo is not null) x.Image(photo).FitArea();
                else x.Column(n =>
                {
                    n.Item().AlignCenter().Width(22).Height(22).Svg(CameraSvg);
                    n.Item().AlignCenter().Text("No photo").FontSize(7).FontColor("9FB0CF");
                });
            });
            var extra = m.PhotoCount(item) - 1;
            card.Item().Element(x => Caption(x, pill, pillColor, extra > 0 ? $"+{extra}" : null,
                t => Spans(t, facts), title, t => Spans(t, details), note));
        });

    /// <summary>
    /// The caption under every photo, in short lines so nothing is cut off at four across:
    /// the reference chip with the key facts on the right, then the title, then one quiet line.
    /// </summary>
    private static void Caption(IContainer c, string pill, string pillColor, string? beside,
        Action<TextDescriptor> facts, string? title, Action<TextDescriptor>? details, string? note = null) =>
        c.BorderTop(0.8f).BorderColor(Line).PaddingHorizontal(6).PaddingTop(3.5f).PaddingBottom(4).Column(cap =>
        {
            cap.Item().Row(r =>
            {
                r.AutoItem().AlignMiddle().Background(pillColor).CornerRadius(3).PaddingHorizontal(4).PaddingVertical(1)
                    .Text(pill).FontSize(6.5f).Bold().FontColor(Colors.White);
                if (beside is not null)
                    r.AutoItem().PaddingLeft(4).AlignMiddle().Text(beside).FontSize(6.5f).SemiBold().FontColor(Label);
                r.RelativeItem().PaddingLeft(4).AlignMiddle().Text(t =>
                {
                    t.AlignRight();
                    t.ClampLines(1);
                    t.DefaultTextStyle(x => x.FontSize(6.5f).FontColor(Label));
                    facts(t);
                });
            });
            cap.Item().PaddingTop(2).Text(string.IsNullOrWhiteSpace(title) ? " " : title.Trim())
                .FontSize(7.5f).SemiBold().FontColor(Ink).ClampLines(1);
            if (details is not null)
                cap.Item().PaddingTop(1).Text(t =>
                {
                    t.ClampLines(1);
                    t.DefaultTextStyle(x => x.FontSize(6.5f).FontColor(Label));
                    details(t);
                });
            // The note written for this camera, only when there is one (no label, no empty line otherwise).
            // One line here; the full text is in the Field Notes table.
            if (!string.IsNullOrWhiteSpace(note))
                cap.Item().PaddingTop(2).Text(t =>
                {
                    t.ClampLines(1);
                    // Yellow highlighter behind the words, like a marked note on paper.
                    t.Span($" {note.Trim().ReplaceLineEndings(" ")} ").FontSize(6.5f).Italic().Medium().FontColor(Ink).BackgroundColor("FFE94D");
                });
        });

    /// <summary>Short facts joined with a middle dot; blanks are skipped.</summary>
    private static void Spans(TextDescriptor t, IReadOnlyList<(string? Text, string? Color, bool Bold)> parts)
    {
        var n = 0;
        foreach (var (text, color, bold) in parts)
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            if (n++ > 0) t.Span(" · ");
            var span = t.Span(text.Trim());
            if (color is not null) span.FontColor(color);
            if (bold) span.Bold();
        }
        if (n == 0) t.Span(" ");
    }

    /// <summary>Photos four across, filling the page width; four rows fit, so 16 to a page. A row never splits.</summary>
    private const int PerRow = 4;

    private static void Grid<T>(IContainer c, IReadOnlyList<T> items, Action<IContainer, T> cell) =>
        c.Column(col =>
        {
            col.Spacing(6);
            foreach (var chunk in items.Chunk(PerRow))
                col.Item().ShowEntire().Row(row =>
                {
                    row.Spacing(7);
                    foreach (var item in chunk) row.RelativeItem().Element(x => cell(x, item));
                    for (var i = chunk.Length; i < PerRow; i++) row.RelativeItem();
                });
        });

    private static void Table(IContainer c, string[] headers, float[] widths, IReadOnlyList<string?[]> rows, int minRows)
    {
        if (minRows == 0 && rows.Count > 0)
        {
            var keep = Enumerable.Range(0, headers.Length)
                .Where(k => k < 2 || rows.Any(r => k < r.Length && !string.IsNullOrWhiteSpace(r[k]))).ToArray();
            headers = keep.Select(k => headers[k]).ToArray();
            widths = keep.Select(k => widths[k]).ToArray();
            rows = rows.Select(r => keep.Select(k => k < r.Length ? r[k] : null).ToArray()).ToList();
        }
        TableBody(c, headers, widths, rows, minRows);
    }

    private static void TableBody(IContainer c, string[] headers, float[] widths, IReadOnlyList<string?[]> rows, int minRows) =>
        c.Border(0.8f).BorderColor(Line).CornerRadius(6).Table(t =>
        {
            t.ColumnsDefinition(cols =>
            {
                foreach (var w in widths)
                    if (w < 0) cols.ConstantColumn(-w); else cols.RelativeColumn(w);
            });
            t.Header(h =>
            {
                foreach (var head in headers)
                    h.Cell().Background(Blue).PaddingVertical(7).PaddingHorizontal(8).Text(head).FontSize(7.5f).Bold()
                        .FontColor(Colors.White).LetterSpacing(0.06f);
            });
            var count = Math.Max(rows.Count, minRows);
            for (var r = 0; r < count; r++)
            {
                string bg = r % 2 == 0 ? BlueSoft : "FFFFFF";
                var values = r < rows.Count ? rows[r] : new string?[headers.Length];
                for (var col = 0; col < headers.Length; col++)
                {
                    var text = col == 0 ? (r + 1).ToString(CultureInfo.InvariantCulture) : values[col] ?? "";
                    var cell = t.Cell().Background(bg).BorderTop(0.6f).BorderColor("DCE4F2").PaddingVertical(6).PaddingHorizontal(8);
                    if (col == 0) cell.AlignCenter().Text(text).FontSize(8).Bold().FontColor(Label);
                    else cell.Text(text).FontSize(8).FontColor(Ink).SemiBold();
                }
            }
        });

    private static string Qty(decimal? q) => q is null ? "" : q.Value.ToString(q.Value % 1 == 0 ? "0" : "0.##", CultureInfo.InvariantCulture);

    // ===== Sections =====

    private static void CameraSection(IContainer c, Model m) => Sectioned(c, m.Num("cameras"), "Installed Existing Cameras", "Photo of each camera", col =>
    {
        var cameras = m.Items("Camera");
        var areas = m.Areas;

        // One grid in floor order, 16 to a page; each card names its floor.
        var inOrder = cameras.OrderBy(x => areas.FindIndex(a => a.Id == x.AreaId) is var k && k >= 0 ? k : int.MaxValue)
            .ThenBy(x => x.SortOrder).ThenBy(x => x.CreatedAt).ToList();
        col.Item().Element(x => Grid(x, inOrder, (cell, cam) => CameraTile(cell, m, cam)));

        var total = cameras.Count;
        var faulty = cameras.Count(x => x.Condition == "Faulty");
        var working = cameras.Count(x => x.Condition is "Good" or "Fair");
        col.Item().PaddingTop(10).ShowEntire().Border(0.8f).BorderColor(Line).CornerRadius(6).PaddingHorizontal(16).PaddingVertical(12).Row(r =>
        {
            r.Spacing(24);
            r.RelativeItem().Element(x => Field(x, "Total Cameras", total.ToString(CultureInfo.InvariantCulture)));
            r.RelativeItem().Element(x => Field(x, "Working", working.ToString(CultureInfo.InvariantCulture)));
            r.RelativeItem().Element(x => Field(x, "Faulty", faulty.ToString(CultureInfo.InvariantCulture)));
        });

        // The same count floor by floor, as a site engineer would tally it on the form.
        if (areas.Count(a => cameras.Any(x => x.AreaId == a.Id)) > 1)
        {
            var rows = areas.Where(a => cameras.Any(x => x.AreaId == a.Id)).Select(a =>
            {
                var on = cameras.Where(x => x.AreaId == a.Id).ToList();
                return new string?[] { null, a.Name, on.Count.ToString(CultureInfo.InvariantCulture),
                    on.Count(x => x.Kind == "Dome").ToString(CultureInfo.InvariantCulture), on.Count(x => x.Kind == "Bullet").ToString(CultureInfo.InvariantCulture),
                    on.Count(x => x.Kind == "PTZ").ToString(CultureInfo.InvariantCulture),
                    on.Count(x => x.Kind is not null and not ("Dome" or "Bullet" or "PTZ")).ToString(CultureInfo.InvariantCulture),
                    on.Count(x => x.Condition == "Good").ToString(CultureInfo.InvariantCulture),
                    on.Count(x => x.Condition == "Fair").ToString(CultureInfo.InvariantCulture), on.Count(x => x.Condition == "Faulty").ToString(CultureInfo.InvariantCulture) };
            }).ToList();
            col.Item().PaddingTop(10).ShowEntire().Element(x => Table(x,
                ["#", "FLOOR / AREA", "TOTAL", "DOME", "BULLET", "PTZ", "OTHER", "GOOD", "FAIR", "FAULTY"],
                [-30, 2.2f, 1, 1, 1.1f, 1, 1.1f, 1, 1, 1.1f], rows, 0));
        }
    });

    private static void EquipmentSection(IContainer c, Model m) => Sectioned(c, m.Num("equipment"), "Installed CCTV Items", null, col =>
    {
        var items = m.FilledItems("Equipment");
        // The table first: it splits row by row, so it fills whatever is left of the page.
        col.Item().Element(x => Table(x,
            ["#", "ITEM", "BRAND / MODEL", "QTY", "CONDITION", "REMARKS"], [-30, 1.2f, 2f, -50, 1.1f, 1.6f],
            items.Select(i => new[] { null, i.Name, i.BrandModel, Qty(i.Quantity), i.Condition, i.Remarks }).ToList(), 0));
        // Then the photos, numbered as in the table.
        var shots = items.Select((i, k) => (Item: i, No: k + 1)).Where(x => m.PhotoCount(x.Item) > 0).ToList();
        if (shots.Count > 0)
            col.Item().PaddingTop(10).Element(x => Grid(x, shots, (cell, s) => PhotoTile(cell, m, s.Item, $"ITEM {s.No}", Orange,
                [(s.Item.Quantity is > 0 ? $"Qty {Qty(s.Item.Quantity)}" : null, Ink, true), (s.Item.Condition, ConditionColor(s.Item.Condition), true)],
                s.Item.Name,
                [(s.Item.BrandModel, null, false)])));
    });

    private static void StockSection(IContainer c, Model m) => Sectioned(c, m.Num("stock"), "Existing Delivered / Stocked Materials", null, col =>
    {
        var items = m.Items("Stock").Where(i => m.Filled(i) || !string.IsNullOrWhiteSpace(i.Name)).ToList();
        col.Item().Element(x => Table(x,
            ["#", "MATERIAL", "BRAND / MODEL", "QTY", "CONDITION", "STORED AT"], [-30, 1.6f, 1.6f, -50, 1.1f, 1.4f],
            items.Select(i => new[] { null, i.Name, i.BrandModel, Qty(i.Quantity), i.Condition, i.StoredAt }).ToList(), 0));
        var shots = items.Select((i, k) => (Item: i, No: k + 1)).Where(x => m.PhotoCount(x.Item) > 0).ToList();
        if (shots.Count > 0)
            col.Item().PaddingTop(10).Element(x => Grid(x, shots, (cell, s) => PhotoTile(cell, m, s.Item, $"STOCK {s.No}", Blue,
                [(s.Item.Quantity is > 0 ? $"Qty {Qty(s.Item.Quantity)}" : null, Ink, true)],
                s.Item.Name,
                [(s.Item.StoredAt, null, false)])));
    });

    private static void MaterialSection(IContainer c, Model m) => Sectioned(c, m.Num("materials"), "Required Materials for DIA", null, col =>
    {
        var items = m.FilledItems("Material");
        col.Item().PaddingTop(10).Element(x => Table(x,
            ["#", "ITEM", "SPECIFICATION", "QTY", "REMARKS"], [-30, 1.6f, 2.2f, -55, 1.6f],
            items.Select(i => new[] { null, i.Name, i.Spec, Qty(i.Quantity), i.Remarks }).ToList(), 0));
    });

    private static void ManpowerSection(IContainer c, Model m) => Sectioned(c, m.Num("manpower"), "Required Manpower for DIA", null, col =>
    {
        var items = m.FilledItems("Manpower");
        col.Item().PaddingTop(10).Element(x => Table(x,
            ["#", "ROLE", "PERSONS", "DAYS", "REMARKS"], [-30, 2f, -70, -60, 1.8f],
            items.Select(i => new[] { null, i.Name, Qty(i.Quantity), Qty(i.Days), i.Remarks }).ToList(), 0));
    });

    private static void NotesSection(IContainer c, Model m) => Sectioned(c, m.Num("notes"), "Notes", "Tick when done", col =>
    {
        var notes = SiteVisitRules.ReadNotes(m.Visit.NotesJson).Where(n => !string.IsNullOrWhiteSpace(n.Text)).ToList();
        col.Item().PaddingTop(10).Border(0.8f).BorderColor(Line).CornerRadius(6).PaddingHorizontal(16).PaddingVertical(10).Column(b =>
        {
            b.Spacing(9);
            for (var i = 0; i < notes.Count; i++)
            {
                var note = i < notes.Count ? notes[i] : null;
                b.Item().Row(r =>
                {
                    var box = r.ConstantItem(11).Height(11).Border(0.9f).BorderColor(note?.Done == true ? Good : "8C9AB3").CornerRadius(2);
                    if (note?.Done == true) box.Background(Good).Padding(1).Svg(TickSvg);
                    r.RelativeItem().PaddingLeft(10).BorderBottom(0.8f).BorderColor("A9B9D6").PaddingBottom(1)
                        .Text(note?.Text ?? " ").FontSize(8.5f).FontColor(Ink);
                });
            }
        });
    });

    /// <summary>
    /// Every typed note in full, against the camera or row it belongs to. Voice notes are for the staff only
    /// and never go in the PDF.
    /// </summary>
    private static void FieldNotesSection(IContainer c, Model m) => Sectioned(c, m.Num("fieldnotes"), "Field Notes", null, col =>
    {
        var order = new[] { "Camera", "Equipment", "Stock", "Material", "Manpower" };
        var items = m.Visit.Items.Where(m.HasFieldNotes)
            .OrderBy(i => Array.IndexOf(order, i.Section))
            .ThenBy(i => i.Section == "Camera" ? m.Areas.FindIndex(a => a.Id == i.AreaId) : 0)
            .ThenBy(i => i.SortOrder).ToList();
        col.Item().PaddingTop(10).Border(0.8f).BorderColor(Line).CornerRadius(6).Table(t =>
        {
            t.ColumnsDefinition(cols => { cols.ConstantColumn(58); cols.RelativeColumn(1.3f); cols.RelativeColumn(3.4f); });
            t.Header(h =>
            {
                foreach (var head in new[] { "REF", "WHERE", "WHAT WAS NOTED" })
                    h.Cell().Background(Blue).PaddingVertical(7).PaddingHorizontal(8).Text(head).FontSize(7.5f).Bold().FontColor(Colors.White).LetterSpacing(0.06f);
            });
            var r = 0;
            foreach (var item in items)
            {
                var bg = r++ % 2 == 0 ? BlueSoft : "FFFFFF";
                t.Cell().Background(bg).BorderTop(0.6f).BorderColor("DCE4F2").Padding(7).Text(m.Refs.GetValueOrDefault(item.Id, "")).FontSize(7.5f).Bold().FontColor(Navy);
                t.Cell().Background(bg).BorderTop(0.6f).BorderColor("DCE4F2").Padding(7).Text(m.Where(item)).FontSize(8).FontColor(Ink).SemiBold();
                t.Cell().Background(bg).BorderTop(0.6f).BorderColor("DCE4F2").Padding(7).Text(item.Notes!.Trim()).FontSize(8).FontColor(Ink);
            }
        });
    });

    /// <summary>The photo log: every photo taken, 16 to a page, captioned with where and when it was taken.</summary>
    private static void PhotoRecord(IContainer c, Model m) => Sectioned(c, m.Num("photos"), "Photo Record", "Every photo taken on this visit", col =>
    {
        var order = new[] { "Camera", "Equipment", "Stock", "Material", "Manpower" };
        var shots = m.Visit.Items
            .OrderBy(i => Array.IndexOf(order, i.Section))
            .ThenBy(i => i.Section == "Camera" ? m.Areas.FindIndex(a => a.Id == i.AreaId) : 0)
            .ThenBy(i => i.SortOrder)
            .SelectMany(i =>
            {
                var photos = m.Photos(i);
                return photos.Select((p, k) => (Item: i, p.Media, p.Image, No: k + 1, Of: photos.Count));
            }).ToList();
        // Sixteen to a page: four across, four rows, square photos.
        col.Item().Element(x => Grid(x, shots, (cell, s) =>
            cell.Border(0.8f).BorderColor(Line).CornerRadius(6).Column(card =>
            {
                var square = m.Squares.GetValueOrDefault(s.Media.Id);
                card.Item().AspectRatio(1).Background(BlueSoft).AlignCenter().AlignMiddle()
                    .Image(square ?? s.Image).FitArea();
                card.Item().Element(e => Caption(e, m.Refs.GetValueOrDefault(s.Item.Id, ""), s.Item.Section == "Camera" ? Blue : Orange,
                    s.Of > 1 ? $"{s.No}/{s.Of}" : null,
                    t => t.Span($"{s.Media.CreatedAt.AddHours(3):dd MMM, HH:mm}"),
                    m.Where(s.Item), null));
            })));
    });

    private static void SignOff(IContainer c, Model m) => c.ShowEntire().Row(row =>
    {
        row.Spacing(18);
        void Box(RowDescriptor r, string title, string? name, Image? signature, DateTime? signedAt) =>
            r.RelativeItem().Border(0.8f).BorderColor(Line).CornerRadius(6).Padding(14).Column(b =>
            {
                b.Item().Text(title).FontSize(8).ExtraBold().FontColor(Navy).LetterSpacing(0.14f);
                b.Item().Height(46).AlignBottom().AlignCenter().Element(x =>
                {
                    if (signature is not null) x.Image(signature).FitArea();
                });
                b.Item().LineHorizontal(1).LineColor(Ink);
                b.Item().PaddingTop(8).Row(f =>
                {
                    f.Spacing(14);
                    f.RelativeItem(2).Element(x => Field(x, "Name", name));
                    if (signedAt is not null)
                        f.ConstantItem(100).Element(x => Field(x, "Date", signedAt?.AddHours(3).ToString("dd MMM yyyy", CultureInfo.InvariantCulture)));
                });
            });
        DateTime? Signed(string role) =>
            m.Visit.Media.Where(x => x.Kind == "Signature" && x.Role == role).OrderByDescending(x => x.CreatedAt).Select(x => (DateTime?)x.CreatedAt).FirstOrDefault();
        var engineer = !string.IsNullOrWhiteSpace(m.Visit.EngineerName) || m.Signature("Engineer") is not null;
        var customer = !string.IsNullOrWhiteSpace(m.Visit.CustomerRepName) || m.Signature("Customer") is not null;
        if (engineer) Box(row, "ENGINEER / TECHNICIAN", m.Visit.EngineerName, m.Signature("Engineer"), Signed("Engineer"));
        if (customer) Box(row, "CUSTOMER REPRESENTATIVE", m.Visit.CustomerRepName, m.Signature("Customer"), Signed("Customer"));
        if (engineer != customer) row.RelativeItem();
    });
}

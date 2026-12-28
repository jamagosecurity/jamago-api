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
                    // The report closes with the Note, then the signatures last. The staff to-do list never goes in the PDF.
                    // The Note and the sign-off stay together on one page (a very long Note may still run over).
                    var noteLength = SiteVisitRules.ReportNotePoints(model.Visit).Sum(p => p.Length);
                    var closing = col.Item();
                    closing = noteLength <= 3000 ? closing.ShowEntire() : closing.EnsureSpace(130);
                    closing.Column(end =>
                    {
                        end.Spacing(10);
                        if (model.Shows("note")) end.Item().Element(c => ReportNoteSection(c, model));
                        end.Item().Element(c => Sectioned(c, model.Num("sign"), "Sign-off", "Engineer / technician and customer",
                            sign => sign.Item().Element(x => SignOff(x, model))));
                    });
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

        /// <summary>The clean copy for the client: no camera notes.</summary>
        public bool ForClient { get; } = forClient;
        /// <summary>A new installation: proposed camera locations, no condition, no installed items or stock.</summary>
        public bool IsNew => Visit.Kind == SiteVisitRules.NewSite;
        public bool HasBody => Numbers().Count > 0;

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
            if (F(v.BuildingFloor) is { } building) rows.Add((BuildingIcon, "BUILDING CONFIGURATION", building, null));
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
                ("equipment", !IsNew && FilledItems("Equipment").Count > 0),
                ("stock", !IsNew && Items("Stock").Any(i => Filled(i) || !string.IsNullOrWhiteSpace(i.Name))),
                ("materials", FilledItems("Material").Count > 0),
                ("manpower", FilledItems("Manpower").Count > 0),
                // Staff notes stay out of the client's copy.
                ("note", SiteVisitRules.ReportNotePoints(v).Count > 0),
                ("sign", true), // always printed: a box not signed in the app is left empty to sign on paper
            };
            var n = 0;
            numbers = has.Where(x => x.On).ToDictionary(x => x.Key, _ => ++n);
            return numbers;
        }

        public List<SiteVisitItem> Items(string section) =>
            Visit.Items.Where(i => i.Section == section).OrderBy(i => i.SortOrder).ThenBy(i => i.CreatedAt).ToList();
        public Image? FirstPhoto(SiteVisitItem item) =>
            Visit.Media.Where(m => m.ItemId == item.Id && m.Kind == "Photo").OrderBy(m => m.CreatedAt)
                .Select(m => Squares.GetValueOrDefault(m.Id) ?? Images.GetValueOrDefault(m.Id)).FirstOrDefault(i => i is not null);
        public int PhotoCount(SiteVisitItem item) => Visit.Media.Count(m => m.ItemId == item.Id && m.Kind == "Photo");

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


        public Image? Signature(string role) =>
            Visit.Media.Where(m => m.Kind == "Signature" && m.Role == role).OrderByDescending(m => m.CreatedAt)
                .Select(m => Squares.GetValueOrDefault(m.Id) ?? Images.GetValueOrDefault(m.Id)).FirstOrDefault(i => i is not null);
    }

    // ===== Headers =====

    // ===== Cover =====

    private const float CoverPad = 44;
    /// <summary>The navy top of the cover; its bottom edge is a soft curve.</summary>
    private const float HeroHeight = 430;
    private static readonly float PageWidth = PageSizes.A4.Width;

    private const string PersonIcon = "<circle cx='12' cy='8' r='4'/><path d='M4 21c0-4.4 3.6-7 8-7s8 2.6 8 7'/>";
    private const string PhoneIcon = "<path d='M5 3h4l2 5-2.5 1.5a11 11 0 0 0 6 6L16 13l5 2v4a2 2 0 0 1-2 2A17 17 0 0 1 3 5a2 2 0 0 1 2-2z'/>";
    private const string MailIcon = "<rect x='3' y='5' width='18' height='14' rx='2'/><path d='M3 7l9 6 9-6'/>";
    private const string PinIcon = "<path d='M12 21s-7-6.2-7-11a7 7 0 0 1 14 0c0 4.8-7 11-7 11z'/><circle cx='12' cy='10' r='2.5'/>";
    private const string BuildingIcon = "<rect x='5' y='3' width='14' height='18' rx='1.5'/><path d='M9 7h1M14 7h1M9 11h1M14 11h1M9 15h1M14 15h1'/>";
    private const string GlobeIcon = "<circle cx='12' cy='12' r='9'/><path d='M3 12h18M12 3c2.5 2.6 3.8 5.6 3.8 9s-1.3 6.4-3.8 9c-2.5-2.6-3.8-5.6-3.8-9S9.5 5.6 12 3z'/>";
    private const string MapIcon = "<path d='M9 4L3 6v14l6-2 6 2 6-2V4l-6 2z'/><path d='M9 4v14M15 6v14'/>";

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
                        p = new SixLabors.ImageSharp.PixelFormats.Rgba32(255, 255, 255, (byte)(p.A * 0.16f));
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
        // The bottom edge: low on the left, sweeping up to the right.
        var shape = $"M0,0 H{N(w)} V{N(h - 92)} C{N(w * 0.7f)},{N(h - 70)} {N(w * 0.42f)},{N(h + 4)} 0,{N(h - 6)} Z";
        return $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 {N(w)} {N(h)}'>"
            + "<defs><linearGradient id='g' x1='0' y1='0' x2='1' y2='1'>"
            + "<stop offset='0' stop-color='#0E2249'/><stop offset='1' stop-color='#1D3F7C'/></linearGradient>"
            + $"<radialGradient id='b' gradientUnits='userSpaceOnUse' cx='{N(w - 40)}' cy='0' r='360'>"
            + "<stop offset='0' stop-color='#3D80DA' stop-opacity='0.5'/><stop offset='1' stop-color='#3D80DA' stop-opacity='0'/></radialGradient></defs>"
            + $"<path d='{shape}' fill='url(#g)'/><path d='{shape}' fill='url(#b)'/></svg>";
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
                l.Layer().Unconstrained().Width(PageWidth).Height(HeroHeight).Svg(HeroSvg(PageWidth, HeroHeight));
                if (GoMark is not null)
                    l.Layer().Unconstrained().TranslateX(PageWidth - 268).TranslateY(118).Width(400).Image(GoMark).FitWidth();
                l.PrimaryLayer().PaddingHorizontal(CoverPad).PaddingTop(40).PaddingBottom(62).Column(h =>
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
                        t.Item().Text(m.IsNew ? "NEW INSTALLATION SURVEY" : "CCTV SURVEY & ASSESSMENT").FontSize(8.5f).SemiBold().FontColor(Orange).LetterSpacing(0.3f);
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
            col.Item().PaddingHorizontal(CoverPad).PaddingTop(18).Element(x => PartyCards(x, m));
            col.Item().Extend().AlignBottom().PaddingBottom(28).AlignCenter()
                .Text("Your security is our concern").Italic().Medium().FontSize(10.5f).FontColor(Orange);
        });
    }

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
        // Light, so it prints clean: a pale panel with a thin line, navy title, the orange number.
        c.PaddingBottom(6).Background(BlueSoft).Border(0.8f).BorderColor(Line).CornerRadius(10).PaddingVertical(6).PaddingHorizontal(16)
            .AlignCenter().Row(row =>
            {
                row.AutoItem().Width(24).Height(24).Background(Orange).CornerRadius(12).AlignCenter().AlignMiddle()
                    .Text(number.ToString(CultureInfo.InvariantCulture)).FontFamily(DocumentFonts.BrandHead).FontSize(11.5f).ExtraBold().FontColor(Colors.White);
                row.AutoItem().PaddingLeft(10).AlignMiddle().Text(title).FontFamily(DocumentFonts.BrandHead).FontSize(15).ExtraBold().FontColor(NavyDeep);
                if (aside is not null)
                    row.AutoItem().PaddingLeft(10).AlignMiddle().Text($"·  {aside}").FontSize(8).FontColor(Label);
            });

    private static void SectionContinued(IContainer c, int number, string title) =>
        c.PaddingBottom(5).AlignCenter().Row(row =>
        {
            row.AutoItem().Width(18).Height(18).Background(Orange).CornerRadius(9).AlignCenter().AlignMiddle()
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
    private static void CameraTile(IContainer c, Model m, SiteVisitItem cam, bool compact = false) =>
        PhotoTile(c, m, cam, m.Refs.GetValueOrDefault(cam.Id, ""), Blue,
            [(cam.Kind, Ink, true), (cam.Condition, ConditionColor(cam.Condition), true)],
            // The zone is the heading above, so the card names just the spot.
            string.IsNullOrWhiteSpace(cam.Name) ? null : cam.Name.Trim(),
            [(cam.BrandModel, null, false)],
            m.ForClient || IsLongNote(cam.Notes) ? null : cam.Notes, compact);

    /// <summary>A comment too long for the card (it is then printed under the row by <see cref="LongNote"/>).</summary>
    private static bool IsLongNote(string? note) =>
        !string.IsNullOrWhiteSpace(note) && (note.Trim().Length > 240 || note.Trim().Count(ch => ch == '\n') >= 4);

    /// <summary>A camera's long comment, whole and full width: the CAM chip, the spot, then the text highlighted.</summary>
    private static void LongNote(IContainer c, string pill, string? place, string note) =>
        c.Border(0.8f).BorderColor(Line).CornerRadius(6).PaddingHorizontal(8).PaddingVertical(6).Column(col =>
        {
            col.Item().Row(r =>
            {
                r.AutoItem().AlignMiddle().Background(Blue).CornerRadius(3).PaddingHorizontal(4).PaddingVertical(1)
                    .Text(pill).FontSize(6.5f).Bold().FontColor(Colors.White);
                if (!string.IsNullOrWhiteSpace(place))
                    r.RelativeItem().PaddingLeft(5).AlignMiddle().Text(place.Trim()).FontSize(7.5f).SemiBold().FontColor(Ink);
            });
            col.Item().PaddingTop(4).Text(t =>
                t.Span($" {note.Trim().ReplaceLineEndings("\n")} ").FontSize(7f).Italic().Medium().FontColor(Ink).BackgroundColor("FFE94D").LineHeight(1.35f));
        });

    /// <summary>A square photo card: the photo, then its caption.</summary>
    private static void PhotoTile(IContainer c, Model m, SiteVisitItem item, string pill, string pillColor,
        IReadOnlyList<(string? Text, string? Color, bool Bold)> facts, string? title,
        IReadOnlyList<(string? Text, string? Color, bool Bold)> details, string? note = null, bool compact = false, bool full = false) =>
        c.Border(0.8f).BorderColor(Line).CornerRadius(6).Column(card =>
        {
            var photo = m.FirstPhoto(item);
            // compact: the whole row has no photo, so a short "No photo" strip instead of an empty square.
            var box = photo is null && compact ? card.Item().Height(40) : card.Item().AspectRatio(1);
            box.Background(BlueSoft).AlignCenter().AlignMiddle().Element(x =>
            {
                if (photo is not null) x.Image(photo).FitArea();
                else if (compact) x.Row(n =>
                {
                    n.AutoItem().AlignMiddle().Width(16).Height(16).Svg(CameraSvg);
                    n.AutoItem().AlignMiddle().PaddingLeft(5).Text("No photo").FontSize(7).FontColor("9FB0CF");
                });
                else x.Column(n =>
                {
                    n.Item().AlignCenter().Width(22).Height(22).Svg(CameraSvg);
                    n.Item().AlignCenter().Text("No photo").FontSize(7).FontColor("9FB0CF");
                });
            });
            var extra = m.PhotoCount(item) - 1;
            card.Item().Element(x => Caption(x, pill, pillColor, extra > 0 ? $"+{extra}" : null,
                t => Spans(t, facts), title, t => Spans(t, details), note, full));
        });

    /// <summary>
    /// The caption under every photo, in short lines so nothing is cut off at four across:
    /// the reference chip with the key facts on the right, then the title, then one quiet line.
    /// </summary>
    private static void Caption(IContainer c, string pill, string pillColor, string? beside,
        Action<TextDescriptor> facts, string? title, Action<TextDescriptor>? details, string? note = null, bool full = false) =>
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
            var name = cap.Item().PaddingTop(2).Text(string.IsNullOrWhiteSpace(title) ? " " : title.Trim())
                .FontSize(7.5f).SemiBold().FontColor(Ink);
            if (!full) name.ClampLines(1);
            if (details is not null)
                cap.Item().PaddingTop(1).Text(t =>
                {
                    if (!full) t.ClampLines(1);
                    t.DefaultTextStyle(x => x.FontSize(6.5f).FontColor(Label));
                    details(t);
                });
            // The note written for this camera, only when there is one (no label, no empty line otherwise).
            // Printed whole, with its own line breaks: the PDF has no other place for it (user, 2026-12-28).
            if (!string.IsNullOrWhiteSpace(note))
                cap.Item().PaddingTop(2).Text(t =>
                {
                    // Yellow highlighter behind the words, like a marked note on paper.
                    t.Span($" {note.Trim().ReplaceLineEndings("\n")} ").FontSize(6.5f).Italic().Medium().FontColor(Ink).BackgroundColor("FFE94D");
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

    /// <summary>A zone's name over its cameras: navy title, the count beside it, a thin line under. Light, so it prints clean.</summary>
    private static void ZoneHeading(IContainer c, string name, string aside) =>
        c.PaddingBottom(7).BorderBottom(0.8f).BorderColor(Line).PaddingBottom(5).Row(r =>
        {
            r.ConstantItem(8).AlignMiddle().Height(8).Background(Orange).CornerRadius(4);
            r.AutoItem().PaddingLeft(8).AlignMiddle().Text(name.Trim()).FontFamily(DocumentFonts.BrandHead).FontSize(12.5f).Bold().FontColor(NavyDeep);
            r.AutoItem().PaddingLeft(8).AlignMiddle().Text(aside).FontSize(8.5f).FontColor(Label);
        });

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
                    // Light, so it prints clean: a pale band a shade deeper than the striped rows, navy text, a line under.
                    h.Cell().Background("E1E9F6").BorderBottom(0.9f).BorderColor(Line).PaddingVertical(7).PaddingHorizontal(8)
                        .Text(head).FontSize(7.5f).Bold().FontColor(NavyDeep).LetterSpacing(0.06f);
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

    private static void CameraSection(IContainer c, Model m) => Sectioned(c, m.Num("cameras"),
        m.IsNew ? "Proposed Camera Locations" : "Installed Existing Cameras", m.IsNew ? "Photo of each location" : "Photo of each camera", col =>
    {
        var cameras = m.Items("Camera");
        var areas = m.Areas;

        // Each zone the technician made (Site Plan, Warehouse 1…) gets its own heading, its cameras under it.
        var groups = areas.Select(a => (Name: a.Name, Cams: cameras.Where(x => x.AreaId == a.Id).ToList()))
            .Append((Name: "Other cameras", Cams: cameras.Where(x => !areas.Any(a => a.Id == x.AreaId)).ToList()))
            .Where(g => g.Cams.Count > 0).ToList();
        static string Count(int n) => n == 1 ? "1 camera" : $"{n} cameras";

        var first = true;
        foreach (var g in groups)
        {
            var cams = g.Cams.OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt).ToList();
            var chunks = cams.Chunk(PerRow).ToList();
            // A row where no camera has a photo prints short boxes instead of big empty squares, so the page is not wasted.
            bool NoPhotos(SiteVisitItem[] row) => row.All(x => m.FirstPhoto(x) is null);
            // Each zone starts on a new row under its own heading. The heading never sits alone at the foot of a
            // page — it needs room for the first row under it — and on a new page it comes again, marked "continued".
            col.Item().PaddingTop(first ? 2 : 12).EnsureSpace(NoPhotos(chunks[0]) ? 110 : 200).Decoration(d =>
            {
                d.Before().Column(h =>
                {
                    h.Item().ShowOnce().Element(x => ZoneHeading(x, g.Name, Count(cams.Count)));
                    h.Item().SkipOnce().Element(x => ZoneHeading(x, g.Name, "continued"));
                });
                d.Content().Column(rows =>
                {
                    rows.Spacing(6);
                    foreach (var chunk in chunks)
                    {
                        var compact = NoPhotos(chunk);
                        rows.Item().ShowEntire().Row(row =>
                        {
                            row.Spacing(7);
                            foreach (var cam in chunk) row.RelativeItem().Element(x => CameraTile(x, m, cam, compact));
                            for (var k = chunk.Length; k < PerRow; k++) row.RelativeItem();
                        });
                        // A long comment does not fit in a quarter-width card: it is printed whole, full width, under
                        // its row (it may run on to the next page), marked with the camera's number.
                        if (!m.ForClient)
                            foreach (var cam in chunk.Where(x => IsLongNote(x.Notes)))
                                rows.Item().Element(x => LongNote(x, m.Refs.GetValueOrDefault(cam.Id, ""), cam.Name, cam.Notes!));
                    }
                });
            });
            first = false;
        }

        var total = cameras.Count;
        var faulty = cameras.Count(x => x.Condition == "Faulty");
        var working = cameras.Count(x => x.Condition is "Good" or "Fair");
        col.Item().PaddingTop(10).ShowEntire().Border(0.8f).BorderColor(Line).CornerRadius(6).PaddingHorizontal(16).PaddingVertical(12).Row(r =>
        {
            r.Spacing(24);
            r.RelativeItem().Element(x => Field(x, m.IsNew ? "Proposed Cameras" : "Total Cameras", total.ToString(CultureInfo.InvariantCulture)));
            if (m.IsNew) { r.RelativeItem(2); return; } // nothing installed yet, so no working / faulty count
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
            if (m.IsNew)
                col.Item().PaddingTop(10).ShowEntire().Element(x => Table(x,
                    ["#", "ZONE", "TOTAL", "DOME", "BULLET", "PTZ", "OTHER"],
                    [-30, 2.6f, 1, 1, 1.1f, 1, 1.1f], rows.Select(r => r[..7]).ToList(), 0));
            else
                col.Item().PaddingTop(10).ShowEntire().Element(x => Table(x,
                    ["#", "ZONE", "TOTAL", "DOME", "BULLET", "PTZ", "OTHER", "GOOD", "FAIR", "FAULTY"],
                    [-30, 2.2f, 1, 1, 1.1f, 1, 1.1f, 1, 1, 1.1f], rows, 0));
        }
    });

    private static void EquipmentSection(IContainer c, Model m) => Sectioned(c, m.Num("equipment"), "Installed CCTV Items", null, col =>
    {
        // No table (user, 2026-12-28): every item is one card with its photo and everything written for it —
        // the full name, the Details, brand / model and remarks — numbered in the order set on the screen.
        var items = m.FilledItems("Equipment").Select((i, k) => (Item: i, No: k + 1)).ToList();
        col.Item().Column(rows =>
        {
            rows.Spacing(6);
            foreach (var chunk in items.Chunk(PerRow))
            {
                // A row where no item has a photo prints short boxes instead of big empty squares.
                var compact = chunk.All(s => m.FirstPhoto(s.Item) is null);
                rows.Item().ShowEntire().Row(row =>
                {
                    row.Spacing(7);
                    foreach (var s in chunk)
                        row.RelativeItem().Element(x => PhotoTile(x, m, s.Item, $"ITEM {s.No}", Orange,
                            [(s.Item.Quantity is > 0 ? $"Qty {Qty(s.Item.Quantity)}" : null, Ink, true), (s.Item.Condition, ConditionColor(s.Item.Condition), true)],
                            s.Item.Name,
                            [(s.Item.Spec, Ink, false), (s.Item.BrandModel, null, false), (s.Item.Remarks, null, false)],
                            compact: compact, full: true));
                    for (var k = chunk.Length; k < PerRow; k++) row.RelativeItem();
                });
            }
        });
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

    /// <summary>The report's Note: its points as bullets, terms-and-conditions style, in both the staff and client copy.</summary>
    private static void ReportNoteSection(IContainer c, Model m) => Sectioned(c, m.Num("note"), "Note", null, col =>
    {
        var points = SiteVisitRules.ReportNotePoints(m.Visit);
        col.Item().PaddingTop(6).Border(0.8f).BorderColor(Line).CornerRadius(6).PaddingHorizontal(16).PaddingVertical(9).Column(b =>
        {
            b.Spacing(6);
            foreach (var point in points)
                b.Item().Row(r =>
                {
                    r.ConstantItem(5).PaddingTop(4.2f).Height(5).Background(Orange).CornerRadius(2.5f);
                    r.RelativeItem().PaddingLeft(9).Text(point).FontSize(8.8f).FontColor(Ink).LineHeight(1.28f);
                });
        });
    });

    private static void SignOff(IContainer c, Model m) => c.ShowEntire().Row(row =>
    {
        row.Spacing(18);
        void Box(RowDescriptor r, string title, string? name, Image? signature, DateTime? signedAt) =>
            r.RelativeItem().Border(0.8f).BorderColor(Line).CornerRadius(6).Padding(11).Column(b =>
            {
                b.Item().Text(title).FontSize(8).ExtraBold().FontColor(Navy).LetterSpacing(0.14f);
                b.Item().Height(40).AlignBottom().AlignCenter().Element(x =>
                {
                    if (signature is not null) x.Image(signature).FitArea();
                });
                b.Item().LineHorizontal(1).LineColor(Ink);
                b.Item().PaddingTop(8).Row(f =>
                {
                    f.Spacing(14);
                    f.RelativeItem(2).Element(x => Field(x, "Name", name));
                    f.ConstantItem(100).Element(x => Field(x, "Date", signedAt?.AddHours(3).ToString("dd MMM yyyy", CultureInfo.InvariantCulture)));
                });
            });
        DateTime? Signed(string role) =>
            m.Visit.Media.Where(x => x.Kind == "Signature" && x.Role == role).OrderByDescending(x => x.CreatedAt).Select(x => (DateTime?)x.CreatedAt).FirstOrDefault();
        // Both boxes always print. Signed in the app: the signature, name and date. Not signed: the box stays
        // empty — signature, name and date lines — to be signed by hand on the printed copy.
        void Party(string title, string role, string? name)
        {
            var signature = m.Signature(role);
            Box(row, title, signature is null ? null : name, signature, signature is null ? null : Signed(role));
        }
        Party("ENGINEER / TECHNICIAN", "Engineer", m.Visit.EngineerName);
        Party("CUSTOMER REPRESENTATIVE", "Customer", m.Visit.CustomerRepName);
    });
}

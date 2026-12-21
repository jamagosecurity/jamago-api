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

    public async Task<byte[]> GenerateAsync(SiteVisit visit, CancellationToken ct)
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
            try { images[m.Id] = Image.FromBinaryData(buffer.ToArray()); }
            catch (Exception) { /* unreadable image: the box shows "No photo" */ }
            if (m.Kind == "Photo" && images.ContainsKey(m.Id))
            {
                try { squares[m.Id] = Image.FromBinaryData(SquareJpeg(buffer.ToArray())); }
                catch (Exception) { /* falls back to the whole photo, fitted */ }
            }
        }

        var model = new Model(visit, images, squares);
        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(0);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(x => x.FontSize(8.5f).FontColor(Ink).FontFamily(DocumentFonts.Body));
            page.Header().Column(h =>
            {
                h.Item().ShowOnce().Element(c => CoverHeader(c, model));
                h.Item().SkipOnce().Element(c => RunningHeader(c, model));
            });
            page.Content().PaddingHorizontal(32).PaddingTop(14).Column(col =>
            {
                col.Spacing(14);
                // EnsureSpace keeps a section title from sitting alone at the foot of a page.
                // Only what was filled in is printed; the sections are numbered in the order they appear.
                col.Item().Element(c => InfoStrip(c, model));
                if (model.Shows("customer")) col.Item().EnsureSpace(90).Element(c => CustomerSection(c, model));
                if (model.Shows("cameras")) col.Item().EnsureSpace(90).Element(c => CameraSection(c, model));
                if (model.Shows("equipment")) col.Item().EnsureSpace(90).Element(c => EquipmentSection(c, model));
                if (model.Shows("stock")) col.Item().EnsureSpace(90).Element(c => StockSection(c, model));
                if (model.Shows("materials")) col.Item().EnsureSpace(90).Element(c => MaterialSection(c, model));
                if (model.Shows("manpower")) col.Item().EnsureSpace(90).Element(c => ManpowerSection(c, model));
                if (model.Shows("notes")) col.Item().EnsureSpace(90).Element(c => NotesSection(c, model));
                if (model.Shows("fieldnotes")) col.Item().EnsureSpace(90).Element(c => FieldNotesSection(c, model));
                if (model.Shows("sign"))
                    col.Item().ShowEntire().Column(sign =>
                    {
                        sign.Item().Element(c => SectionTitle(c, model.Num("sign"), "Sign-off", "Engineer and customer"));
                        sign.Item().PaddingTop(10).Element(c => SignOff(c, model));
                    });
                if (model.Shows("photos"))
                {
                    col.Item().PageBreak();
                    col.Item().Element(c => PhotoRecord(c, model));
                }
            });
            page.Footer().PaddingHorizontal(32).PaddingBottom(16).Column(f =>
            {
                f.Item().LineHorizontal(1).LineColor(Line);
                f.Item().PaddingTop(6).Row(r =>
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
        })).GeneratePdf();
    }

    /// <summary>Centre crop to a square, turned upright, 900 px, JPEG — so every tile on the photo pages is the same size.</summary>
    private static byte[] SquareJpeg(byte[] data)
    {
        using var img = SixLabors.ImageSharp.Image.Load(data);
        img.Mutate(x => x.AutoOrient());
        var side = Math.Min(img.Width, img.Height);
        img.Mutate(x => x
            .Crop(new SixLabors.ImageSharp.Rectangle((img.Width - side) / 2, (img.Height - side) / 2, side, side))
            .Resize(Math.Min(side, 900), Math.Min(side, 900)));
        using var outStream = new MemoryStream();
        img.Save(outStream, new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder { Quality = 82 });
        return outStream.ToArray();
    }

    private sealed class Model(SiteVisit v, Dictionary<Guid, Image> images, Dictionary<Guid, Image> squares)
    {
        public SiteVisit Visit { get; } = v;
        public Dictionary<Guid, Image> Images { get; } = images;
        public Dictionary<Guid, Image> Squares { get; } = squares;

        /// <summary>A row someone actually filled in — a preset name on its own (e.g. "NVR") is not.</summary>
        public bool Filled(SiteVisitItem i) =>
            (i.Quantity ?? 0) > 0 || (i.Days ?? 0) > 0 || !string.IsNullOrWhiteSpace(i.Condition)
            || !string.IsNullOrWhiteSpace(i.BrandModel) || !string.IsNullOrWhiteSpace(i.Spec)
            || !string.IsNullOrWhiteSpace(i.Remarks) || !string.IsNullOrWhiteSpace(i.StoredAt)
            || !string.IsNullOrWhiteSpace(i.Notes) || Visit.Media.Any(x => x.ItemId == i.Id && x.Kind is "Photo" or "Voice");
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
                ("customer", new[] { v.CustomerName, v.ContactPerson, v.Phone, v.Email, v.SiteAddress, v.BuildingFloor, v.MapPin }.Any(x => !string.IsNullOrWhiteSpace(x)) || v.Latitude is not null),
                ("cameras", Items("Camera").Count > 0),
                ("equipment", FilledItems("Equipment").Count > 0),
                ("stock", Items("Stock").Any(i => Filled(i) || !string.IsNullOrWhiteSpace(i.Name))),
                ("materials", FilledItems("Material").Count > 0),
                ("manpower", FilledItems("Manpower").Count > 0),
                ("notes", SiteVisitRules.ReadNotes(v.NotesJson).Any(n => !string.IsNullOrWhiteSpace(n.Text))),
                ("fieldnotes", v.Items.Any(HasFieldNotes)),
                ("sign", HasSignOff),
                ("photos", v.Items.Any(i => Photos(i).Count > 0)),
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
        public List<SiteVisitMedia> Voices(SiteVisitItem item) =>
            Visit.Media.Where(m => m.ItemId == item.Id && m.Kind == "Voice").OrderBy(m => m.CreatedAt).ToList();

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

        /// <summary>The typed note, cut short for a card; the whole note and every voice note are in "Field notes".</summary>
        public string? ShortNote(SiteVisitItem item)
        {
            var note = item.Notes?.Trim();
            if (string.IsNullOrEmpty(note)) return Voices(item).Count > 0 ? "Voice note — see Field notes" : null;
            return note.Length <= 120 ? note : note[..117].TrimEnd() + "…";
        }

        public bool HasFieldNotes(SiteVisitItem item) =>
            !string.IsNullOrWhiteSpace(item.Notes) || Voices(item).Count > 0;
        public Image? Signature(string role) =>
            Visit.Media.Where(m => m.Kind == "Signature" && m.Role == role).OrderByDescending(m => m.CreatedAt)
                .Select(m => Squares.GetValueOrDefault(m.Id) ?? Images.GetValueOrDefault(m.Id)).FirstOrDefault(i => i is not null);
    }

    // ===== Headers =====

    private static void CoverHeader(IContainer c, Model m) => c.Column(col =>
    {
        col.Item().Background(NavyDeep).PaddingHorizontal(32).PaddingTop(26).PaddingBottom(16).Row(row =>
        {
            row.RelativeItem().Column(t =>
            {
                t.Item().Text("CCTV SURVEY & ASSESSMENT").FontSize(8).Bold().FontColor(Orange).LetterSpacing(0.25f);
                t.Item().PaddingTop(6).Text("Site Visit Report").FontSize(26).ExtraBold().FontColor(Colors.White);
                t.Item().PaddingTop(4).Text("Existing system review, stock check & requirements").FontSize(9.5f).FontColor("C9D6EE");
            });
            row.ConstantItem(150).Column(t =>
            {
                t.Item().Background(Colors.White).CornerRadius(8).Padding(8).Height(62).AlignCenter().AlignMiddle()
                    .Image(DocumentLook.Logo).FitArea();
                t.Item().PaddingTop(8).AlignRight().Text("Your security is our concern").Italic().FontSize(8).FontColor(Orange);
            });
        });
        col.Item().Height(5).Background(Orange);
    });

    private static void RunningHeader(IContainer c, Model m) => c.Column(col =>
    {
        col.Item().PaddingHorizontal(32).PaddingTop(18).PaddingBottom(10).Row(row =>
        {
            row.ConstantItem(96).Height(34).AlignLeft().AlignMiddle().Image(DocumentLook.Logo).FitArea();
            row.RelativeItem().AlignRight().Column(t =>
            {
                t.Item().AlignRight().Text("SITE VISIT REPORT").FontSize(12).ExtraBold().FontColor(Navy);
                t.Item().AlignRight().Text(x =>
                {
                    x.Span("Report No.  ").FontSize(8).FontColor(Label);
                    x.Span(m.Visit.Number).FontSize(8).Bold().FontColor(Ink);
                });
            });
        });
        col.Item().Height(3).Background(Navy);
        col.Item().Height(2).Background(Orange);
    });

    // ===== Pieces =====

    /// <summary>Centred heading: line · number + title · line, with the small note centred beneath.</summary>
    private static void SectionTitle(IContainer c, int number, string title, string? aside = null) => c.Column(col =>
    {
        col.Item().Row(row =>
        {
            row.RelativeItem().PaddingRight(10).AlignMiddle().LineHorizontal(1).LineColor(Line);
            row.ConstantItem(20).Height(20).Background(Navy).CornerRadius(10).AlignCenter().AlignMiddle()
                .Text(number.ToString(CultureInfo.InvariantCulture)).FontSize(8.5f).Bold().FontColor(Colors.White);
            row.AutoItem().PaddingLeft(9).AlignMiddle().Text(title).FontSize(12.5f).Bold().FontColor(Navy);
            row.RelativeItem().PaddingLeft(10).AlignMiddle().LineHorizontal(1).LineColor(Line);
        });
        if (aside is not null) col.Item().PaddingTop(2).AlignCenter().Text(aside).FontSize(7.5f).FontColor(Label);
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

    private static void Pill(IContainer c, string text, string color) =>
        c.Background(color).CornerRadius(7).PaddingHorizontal(7).PaddingVertical(2).Text(text).FontSize(7).Bold().FontColor(Colors.White);

    /// <summary>Same tile as the Photo Record: square photo, clean, then label + title on the line under it.</summary>
    private static void PhotoBox(IContainer c, Image? photo, string pill, string pillColor, int extra, string? title = null) =>
        c.Column(col =>
        {
            col.Item().AspectRatio(1).Background(BlueSoft).AlignCenter().AlignMiddle().Element(x =>
            {
                if (photo is not null) x.Image(photo).FitArea();
                else x.Column(n =>
                {
                    n.Item().AlignCenter().Width(22).Height(22).Svg(CameraSvg);
                    n.Item().AlignCenter().Text("No photo").FontSize(7).FontColor("9FB0CF");
                });
            });
            col.Item().PaddingHorizontal(6).PaddingTop(5).Row(r =>
            {
                r.AutoItem().Background(pillColor).CornerRadius(3).PaddingHorizontal(4).PaddingVertical(1)
                    .Text(pill).FontSize(6.5f).Bold().FontColor(Colors.White);
                if (!string.IsNullOrWhiteSpace(title))
                    r.RelativeItem().PaddingLeft(5).AlignMiddle().Text(title.Trim()).FontSize(7.5f).SemiBold().FontColor(Ink).ClampLines(1);
                if (extra > 0) r.RelativeItem().AlignRight().AlignMiddle().Text($"+{extra} photos").FontSize(6.5f).FontColor(Label);
            });
        });

    private static void Card(IContainer c, Action<IContainer> photo, Action<ColumnDescriptor> body) =>
        c.Border(0.8f).BorderColor(Line).CornerRadius(6).Column(col =>
        {
            col.Item().Element(photo);
            col.Item().BorderTop(0.8f).BorderColor(Line).Padding(6).Column(b => { b.Spacing(3); body(b); });
        });

    private static void Grid<T>(IContainer c, IReadOnlyList<T> items, int perRow, Action<IContainer, T> cell) => c.Column(col =>
    {
        col.Spacing(8);
        foreach (var chunk in items.Chunk(perRow))
            col.Item().ShowEntire().Row(row =>
            {
                row.Spacing(8);
                foreach (var item in chunk) row.RelativeItem().Element(x => cell(x, item));
                for (var i = chunk.Length; i < perRow; i++) row.RelativeItem();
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

    private static void InfoStrip(IContainer c, Model m) => c.Border(0.8f).BorderColor(Line).CornerRadius(6).Row(row =>
    {
        void Cell(RowDescriptor r, string label, string value, bool last = false)
        {
            var cell = r.RelativeItem();
            if (!last) cell = cell.BorderRight(0.8f).BorderColor(Line);
            cell.PaddingHorizontal(14).PaddingVertical(10).Column(x =>
            {
                x.Item().Text(label).FontSize(7.5f).Bold().FontColor(Label).LetterSpacing(0.12f);
                x.Item().PaddingTop(4).Text(value).FontSize(10).Bold().FontColor(Ink);
            });
        }
        Cell(row, "REPORT NO.", m.Visit.Number);
        Cell(row, "VISIT DATE", m.Visit.VisitDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture));
        Cell(row, "VISITED BY", m.Visit.EngineerName ?? SiteVisitRules.PersonName(m.Visit.CreatedByName) ?? "", last: true);
    });

    private static void CustomerSection(IContainer c, Model m) => c.Column(col =>
    {
        var v = m.Visit;
        col.Item().Element(x => SectionTitle(x, m.Num("customer"), "Customer Details & Location"));
        var pin = v.MapPin ?? (v.Latitude is double lat && v.Longitude is double lng
            ? string.Create(CultureInfo.InvariantCulture, $"{lat:0.000000}, {lng:0.000000}") : null);
        var fields = new (string Label, string? Value)[]
        {
            ("Customer / Company", v.CustomerName), ("Contact Person", v.ContactPerson), ("Phone", v.Phone), ("Email", v.Email),
            ("Site Address", v.SiteAddress), ("Building / Floor", v.BuildingFloor), ("Location / Map Pin", pin),
        }.Where(f => !string.IsNullOrWhiteSpace(f.Value)).ToList();
        col.Item().PaddingTop(10).Border(0.8f).BorderColor(Line).CornerRadius(6).Padding(16).Column(b =>
        {
            b.Spacing(13);
            foreach (var pair in fields.Chunk(2))
                b.Item().Row(r =>
                {
                    r.Spacing(24);
                    foreach (var f in pair) r.RelativeItem().Element(x => Field(x, f.Label, f.Value));
                    if (pair.Length == 1) r.RelativeItem();
                });
        });
    });

    private static void CameraSection(IContainer c, Model m) => c.Column(col =>
    {
        var cameras = m.Items("Camera");
        var areas = m.Areas;
        col.Item().Element(x => SectionTitle(x, m.Num("cameras"), "Installed Existing Cameras", "Photo of each camera"));

        foreach (var area in areas)
        {
            var onFloor = cameras.Where(x => x.AreaId == area.Id).ToList();
            if (onFloor.Count == 0) continue;
            col.Item().PaddingTop(10).EnsureSpace(120).Column(floor => {
            floor.Item().Row(r =>
            {
                r.AutoItem().Background(Navy).CornerRadius(4).PaddingHorizontal(8).PaddingVertical(3)
                    .Text(area.Name.ToUpperInvariant()).FontSize(8).Bold().FontColor(Colors.White).LetterSpacing(0.08f);
                r.AutoItem().PaddingLeft(8).AlignMiddle().Text($"{onFloor.Count} camera{(onFloor.Count == 1 ? "" : "s")} · " +
                    $"{onFloor.Count(x => x.Condition == "Faulty")} faulty").FontSize(7.5f).FontColor(Label);
            });
            floor.Item().PaddingTop(6).Element(x => Grid(x, onFloor, 3, (cell, cam) => Card(cell,
                photo => PhotoBox(photo, m.FirstPhoto(cam), m.Refs[cam.Id], Blue, Math.Max(0, m.PhotoCount(cam) - 1), m.Where(cam)),
                body =>
                {
                    // Only what was chosen: no empty lines or unticked boxes.
                    if (!string.IsNullOrWhiteSpace(cam.Kind) || !string.IsNullOrWhiteSpace(cam.Condition))
                        body.Item().Row(r =>
                        {
                            r.Spacing(4);
                            if (!string.IsNullOrWhiteSpace(cam.Kind)) r.AutoItem().Element(x => Pill(x, cam.Kind.ToUpperInvariant(), Blue));
                            if (!string.IsNullOrWhiteSpace(cam.Condition)) r.AutoItem().Element(x => Pill(x, cam.Condition.ToUpperInvariant(), ConditionColor(cam.Condition)));
                        });
                    if (!string.IsNullOrWhiteSpace(cam.BrandModel))
                        body.Item().Text($"Model: {cam.BrandModel}").FontSize(7).FontColor(Ink);
                    if (m.ShortNote(cam) is { } notes)
                        body.Item().Element(x => NoteBox(x, notes));
                })));
            });
        }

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
                    on.Count(x => x.Kind == "PTZ").ToString(CultureInfo.InvariantCulture), on.Count(x => x.Condition == "Good").ToString(CultureInfo.InvariantCulture),
                    on.Count(x => x.Condition == "Fair").ToString(CultureInfo.InvariantCulture), on.Count(x => x.Condition == "Faulty").ToString(CultureInfo.InvariantCulture) };
            }).ToList();
            col.Item().PaddingTop(10).ShowEntire().Element(x => Table(x,
                ["#", "FLOOR / AREA", "TOTAL", "DOME", "BULLET", "PTZ", "GOOD", "FAIR", "FAULTY"],
                [-30, 2.2f, 1, 1, 1.1f, 1, 1, 1, 1.1f], rows, 0));
        }
    });

    private static void NoteBox(IContainer c, string text) =>
        c.Background("FFF7EA").BorderLeft(2).BorderColor(Orange).PaddingVertical(3).PaddingHorizontal(5)
            .Text(text).FontSize(7).FontColor("5A4220");

    private static void EquipmentSection(IContainer c, Model m) => c.Column(col =>
    {
        var items = m.FilledItems("Equipment");
        col.Item().Element(x => SectionTitle(x, m.Num("equipment"), "Installed CCTV Items"));
        var withPhotos = items.Where(i => m.PhotoCount(i) > 0 || i.Condition != null || !string.IsNullOrWhiteSpace(i.Spec)).ToList();
        if (withPhotos.Count > 0)
            col.Item().PaddingTop(10).Element(x => Grid(x, withPhotos, 3, (cell, item) => Card(cell,
                photo => PhotoBox(photo, m.FirstPhoto(item), (item.Name ?? "Item").ToUpperInvariant(), Orange, Math.Max(0, m.PhotoCount(item) - 1), item.BrandModel),
                body =>
                {
                    if (!string.IsNullOrWhiteSpace(item.Spec))
                        body.Item().Element(x => Field(x, item.Kind ?? "Details", item.Spec));
                    if (!string.IsNullOrWhiteSpace(item.Condition))
                        body.Item().Row(r => r.AutoItem().Element(x => Pill(x, item.Condition.ToUpperInvariant(), ConditionColor(item.Condition))));
                    if (m.ShortNote(item) is { } notes)
                        body.Item().Element(x => NoteBox(x, notes));
                })));
        col.Item().PaddingTop(10).Element(x => Table(x,
            ["#", "ITEM", "BRAND / MODEL", "QTY", "CONDITION", "REMARKS"], [-30, 1.2f, 2f, -50, 1.1f, 1.6f],
            items.Select(i => new[] { null, i.Name, i.BrandModel, Qty(i.Quantity), i.Condition, i.Remarks }).ToList(), 0));
    });

    private static void StockSection(IContainer c, Model m) => c.Column(col =>
    {
        var items = m.Items("Stock").Where(i => m.Filled(i) || !string.IsNullOrWhiteSpace(i.Name)).ToList();
        col.Item().Element(x => SectionTitle(x, m.Num("stock"), "Existing Delivered / Stocked Materials"));
        var withPhotos = items.Where(i => m.PhotoCount(i) > 0).ToList();
        if (withPhotos.Count > 0)
        {
            var index = 0;
            var numbered = withPhotos.Select(i => (Item: i, No: ++index)).ToList();
            col.Item().PaddingTop(10).Element(x => Grid(x, numbered, 3, (cell, s) => Card(cell,
                photo => PhotoBox(photo, m.FirstPhoto(s.Item), $"STOCK {s.No}", Blue, Math.Max(0, m.PhotoCount(s.Item) - 1), s.Item.Name),
                body =>
                {
                    if (s.Item.Quantity is not null) body.Item().Element(x => Field(x, "Qty", Qty(s.Item.Quantity)));
                })));
        }
        col.Item().PaddingTop(10).Element(x => Table(x,
            ["#", "MATERIAL", "BRAND / MODEL", "QTY", "CONDITION", "STORED AT"], [-30, 1.6f, 1.6f, -50, 1.1f, 1.4f],
            items.Select(i => new[] { null, i.Name, i.BrandModel, Qty(i.Quantity), i.Condition, i.StoredAt }).ToList(), 0));
    });

    private static void MaterialSection(IContainer c, Model m) => c.Column(col =>
    {
        var items = m.FilledItems("Material");
        col.Item().Element(x => SectionTitle(x, m.Num("materials"), "Required Materials for DIA"));
        col.Item().PaddingTop(10).Element(x => Table(x,
            ["#", "ITEM", "SPECIFICATION", "QTY", "REMARKS"], [-30, 1.6f, 2.2f, -55, 1.6f],
            items.Select(i => new[] { null, i.Name, i.Spec, Qty(i.Quantity), i.Remarks }).ToList(), 0));
    });

    private static void ManpowerSection(IContainer c, Model m) => c.Column(col =>
    {
        var items = m.FilledItems("Manpower");
        col.Item().Element(x => SectionTitle(x, m.Num("manpower"), "Required Manpower for DIA"));
        col.Item().PaddingTop(10).Element(x => Table(x,
            ["#", "ROLE", "PERSONS", "DAYS", "REMARKS"], [-30, 2f, -70, -60, 1.8f],
            items.Select(i => new[] { null, i.Name, Qty(i.Quantity), Qty(i.Days), i.Remarks }).ToList(), 0));
    });

    private static void NotesSection(IContainer c, Model m) => c.Column(col =>
    {
        var notes = SiteVisitRules.ReadNotes(m.Visit.NotesJson).Where(n => !string.IsNullOrWhiteSpace(n.Text)).ToList();
        col.Item().Element(x => SectionTitle(x, m.Num("notes"), "Notes", "Tick when done"));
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

    /// <summary>Every note and voice note in full, against the camera or row it belongs to.</summary>
    private static void FieldNotesSection(IContainer c, Model m) => c.Column(col =>
    {
        col.Item().Element(x => SectionTitle(x, m.Num("fieldnotes"), "Field Notes & Voice Notes", "Voice notes written from the recordings"));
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
                t.Cell().Background(bg).BorderTop(0.6f).BorderColor("DCE4F2").Padding(7).Column(x =>
                {
                    x.Spacing(4);
                    if (!string.IsNullOrWhiteSpace(item.Notes)) x.Item().Text(item.Notes.Trim()).FontSize(8).FontColor(Ink);
                    foreach (var voice in m.Voices(item))
                        x.Item().Row(vr =>
                        {
                            var length = voice.DurationSeconds is int s ? $"{s / 60}:{s % 60:00}" : "";
                            vr.ConstantItem(50).PaddingTop(1).AlignTop().AlignLeft().Background(Orange).CornerRadius(3).PaddingHorizontal(4).PaddingVertical(1)
                                .Text($"VOICE {length}".Trim()).FontSize(6).Bold().FontColor(Colors.White);
                            var said = string.IsNullOrWhiteSpace(voice.Transcript) ? "(recording kept — no text written)" : voice.Transcript.Trim();
                            var line = vr.RelativeItem().PaddingLeft(4).Text(said).FontSize(8).FontColor(Ink);
                            if (said.Any(ch => ch is >= '\u0600' and <= '\u06FF')) line.AlignRight(); // Arabic reads from the right
                        });
                });
            }
        });
    });

    /// <summary>The photo log: every photo large, two to a row, captioned with where it was taken.</summary>
    private static void PhotoRecord(IContainer c, Model m) => c.Column(col =>
    {
        col.Item().Element(x => SectionTitle(x, m.Num("photos"), "Photo Record", "Every photo taken on this visit"));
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
        // Nine to a page: three rows of three square photos, a fresh page after every nine.
        col.Item().PaddingTop(10).Column(g =>
        {
            g.Spacing(10);
            var pages = shots.Chunk(9).ToList();
            for (var p = 0; p < pages.Count; p++)
            {
                if (p > 0) g.Item().PageBreak();
                foreach (var trio in pages[p].Chunk(3))
                    g.Item().ShowEntire().Row(row =>
                    {
                        row.Spacing(10);
                        foreach (var s in trio)
                            row.RelativeItem().Border(0.8f).BorderColor(Line).CornerRadius(6).Column(card =>
                            {
                                var square = m.Squares.GetValueOrDefault(s.Media.Id);
                                card.Item().AspectRatio(1).Background(BlueSoft).AlignCenter().AlignMiddle()
                                    .Image(square ?? s.Image).FitArea();
                                card.Item().BorderTop(0.8f).BorderColor(Line).PaddingHorizontal(6).PaddingVertical(5).Column(cap =>
                                {
                                    cap.Item().Row(r =>
                                    {
                                        r.AutoItem().Background(s.Item.Section == "Camera" ? Blue : Orange).CornerRadius(3).PaddingHorizontal(4).PaddingVertical(1)
                                            .Text(m.Refs.GetValueOrDefault(s.Item.Id, "")).FontSize(6.5f).Bold().FontColor(Colors.White);
                                        r.RelativeItem().PaddingLeft(5).Text(m.Where(s.Item)).FontSize(7.5f).SemiBold().FontColor(Ink).ClampLines(1);
                                    });
                                    cap.Item().PaddingTop(2).Text($"{s.No}/{s.Of} · {s.Media.CreatedAt.AddHours(3):dd MMM, HH:mm}").FontSize(6.5f).FontColor(Label);
                                });
                            });
                        for (var k = trio.Length; k < 3; k++) row.RelativeItem();
                    });
            }
        });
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
                        f.RelativeItem(1).Element(x => Field(x, "Date", signedAt?.AddHours(3).ToString("dd MMM yyyy", CultureInfo.InvariantCulture)));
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

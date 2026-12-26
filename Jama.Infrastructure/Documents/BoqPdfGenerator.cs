using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Jama.Infrastructure.Documents;

/// <summary>
/// Renders a bill of quantities as a branded PDF.
///
/// Shares the palette and embedded logo with the invoice and quotation
/// generators so everything a client receives looks like one company. The
/// layout is its own: a BOQ is read section by section, with a subtotal at the
/// foot of each, which neither of the others needs.
/// </summary>
public sealed class BoqPdfGenerator : IBoqPdfGenerator
{
    // Headings, rules and links: the deep navy the user picked (was #2594D2 / #1A7BB5).
    private static readonly Color Brand = Color.FromHex("#1E2A5A");
    private static readonly Color BrandStrong = Color.FromHex("#1E2A5A");
    private static readonly Color Accent = Color.FromHex("#C2660F");
    private static readonly Color Ink = Color.FromHex("#0F2846");
    private static readonly Color InkSoft = Color.FromHex("#3E5872");
    private static readonly Color Muted = Color.FromHex("#7C93A6");
    private static readonly Color PanelBg = Color.FromHex("#F2F8FC");
    private static readonly Color PanelBorder = Color.FromHex("#DCEAF4");
    private static readonly Color SectionBg = Color.FromHex("#EAF3FA");
    /// <summary>Alternate-row tint, deliberately part-transparent so the
    /// watermark beneath still reads through it.</summary>
    private static readonly Color RowAlt = Color.FromHex("#66F2F8FC");
    private static readonly Color Line = Color.FromHex("#E3EBF1");
    private static readonly Color White = Color.FromHex("#FFFFFF");
    /// <summary>The item table's title bar: the deep navy the user picked.</summary>
    private static readonly Color TitleBarBg = Color.FromHex("#1E2A5A");
    /// <summary>The draft stamp's red, at ~28% alpha (8-digit ARGB hex — the
    /// same translucency trick <see cref="RowAlt"/> uses, since QuestPDF has no
    /// runtime opacity API). Strong enough to read clearly on white, faint
    /// enough that the tables underneath stay legible through it.</summary>
    private static readonly Color DraftRed = Color.FromHex("#47D1273D");

    private static readonly byte[] LogoBytes =
        LoadEmbedded("Jama.Infrastructure.Documents.Assets.jamago-logo-navy.png");

    /// <summary>The tall quote lockup, pre-faded to the same ~10% the invoice
    /// watermark uses. QuestPDF has no opacity element, so the fade is baked into
    /// the asset rather than applied at render time.</summary>
    private static readonly byte[] WatermarkBytes =
        LoadEmbedded("Jama.Infrastructure.Documents.Assets.jamago-quote-watermark.png");

    /// <summary>Static QR to the website, printed in the top-right corner of both
    /// proposal pages. The target never varies, so it is a build-time asset rather
    /// than something generated per document.</summary>
    private static readonly byte[] QrBytes =
        LoadEmbedded("Jama.Infrastructure.Documents.Assets.jamago-qr.png");

    /// <summary>
    /// Maker's marks, keyed by every spelling that should resolve to one.
    ///
    /// Mirrors CAMERA_BRANDS in the Angular client, deliberately: the quotation
    /// on screen and the quotation in the client's hand have to show the same
    /// logo for the same brand. A brand with no artwork here simply prints its
    /// name, which is why the fallback is not an error.
    /// </summary>
    private static readonly Dictionary<string, byte[]> BrandMarks = BuildBrandMarks();

    private static Dictionary<string, byte[]> BuildBrandMarks()
    {
        // Mirrors CAMERA_BRANDS in the Angular client, alias for alias: the
        // quotation on screen and the quotation in the client's hand have to show
        // the same logo for the same brand, and the brand field is free text.
        var files = new (string File, string[] Aliases)[]
        {
            // The house brand, on its own service and supply lines.
            ("jamago", ["jama go", "jamago", "jama-go"]),

            ("hikvision", ["hikvision", "hik"]),
            ("dahua", ["dahua", "dahua technology"]),
            ("uniview", ["uniview", "unv"]),
            ("tiandy", ["tiandy"]),

            ("abb", ["abb"]),
            ("allied-telesis", ["allied telesis", "allied-telesis", "alliedtelesis", "allied telesyn"]),
            ("alston", ["alston", "alston systems", "alston system"]),
            ("apsys", ["apsys", "apsys networks"]),
            ("aqara", ["aqara"]),
            ("aruba", ["aruba", "aruba networks", "hpe aruba"]),
            ("atnt", ["atnt"]),
            ("axis", ["axis", "axis communications"]),
            ("bolein", ["bolein"]),
            ("bosch", ["bosch"]),
            ("bose", ["bose"]),
            ("cisco", ["cisco"]),
            ("dell", ["dell"]),
            ("dsppa", ["dsppa"]),
            ("huawei", ["huawei"]),
            ("itc", ["itc"]),
            ("kstar", ["kstar", "k-star", "k star"]),
            ("lifesmart", ["lifesmart", "life smart"]),
            ("loxone", ["loxone"]),
            ("lutron", ["lutron"]),
            ("netcon", ["netcon", "net con"]),
            ("netgear", ["netgear", "net gear"]),
            ("norden", ["norden"]),
            ("orvibo", ["orvibo", "orivibo"]),
            ("panduit", ["panduit"]),
            ("pelco", ["pelco"]),
            ("reolink", ["reolink"]),
            ("samsung", ["samsung", "samsung electronics"]),
            ("seagate", ["seagate", "seagete"]),
            ("sonos", ["sonos"]),
            ("televes", ["televes", "televés"]),
            ("toshiba", ["toshiba"]),
            ("tp-link", ["tp-link", "tplink", "tp link"]),
            ("ultima", ["ultima"]),
            ("wd", ["wd", "western digital"]),
            ("wi-tek", ["wi-tek", "witek", "wi tek"]),
            ("wisenet", ["wisenet", "hanwha", "hanwha vision"]),
            ("xgimi", ["xgimi", "gimi"]),
            ("zyxel", ["zyxel", "zy xel", "zy-xel"]),
        };

        var marks = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        foreach (var (file, aliases) in files)
        {
            var bytes = LoadEmbedded($"Jama.Infrastructure.Documents.Assets.brands.{file}.webp");
            if (bytes.Length == 0) continue;

            foreach (var alias in aliases)
                marks[alias] = bytes;
        }

        return marks;
    }

    private static byte[]? BrandMark(string? brand) =>
        !string.IsNullOrWhiteSpace(brand) && BrandMarks.TryGetValue(brand.Trim(), out var bytes)
            ? bytes
            : null;

    private static byte[] LoadEmbedded(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        if (stream is null) return [];

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>How long a quotation stands. Two weeks, counted from the issue
    /// date — long enough for a client to decide, short enough that supplier
    /// prices have not moved underneath us.</summary>
    internal const int ValidityDays = 14;

    // ===== Letterhead =====
    //
    // Mirrors the contact component on the public site. Both are typed out
    // rather than shared, which is a real duplication — but a client-facing
    // document must not start printing a blank address because a service was
    // not wired up, and there is no configuration source for these yet.

    internal const string CompanyName = "Jama Go Security Equipment";
    internal const string CompanyShort = "Jama Go";
    private const string CompanyShortAr = "شركة جاما جو";
    internal const string CompanyTagline = "A trusted partner to customers and suppliers";
    internal const string CompanyAddress =
        "Unit 41, Zone 56, Street 340, Building No. 349, Al Ain Complex, Salwa Road";
    internal const string CompanyCity = "Doha – Qatar";
    // Listed one per line on the letterhead, the way a switchboard is printed,
    // rather than run together on one line separated by dots.
    internal const string CompanyPhone1 = "+974 3064 4006";
    internal const string CompanyPhone2 = "+974 3139 5879";
    internal const string CompanyPhone3 = "+974 4001 3599";
    internal const string CompanyEmail = "info@jamago.qa";
    internal const string CompanyWebsite = "www.jamago.qa";

    /// <summary>One clause of the commercial offer. <paramref name="Body"/> is the
    /// paragraph beneath the heading, where there is one; the bullets follow it.</summary>
    private sealed record Term(string Heading, string? Body, string[] Bullets)
    {
        /// <summary>A line set bold on its own between the body and the list. The
        /// validity term is the one clause a client actually has to act on, so it
        /// is lifted out of the paragraph rather than buried in it.</summary>
        public string? Emphasis { get; init; }

        /// <summary>Numbers the list 1., 2., 3. instead of bulleting it. Only the
        /// validity clause does this: its points are referred to by number when a
        /// client queries a price.</summary>
        public bool Numbered { get; init; }
    }

    /// <summary>
    /// The standing commercial terms, printed ahead of the priced tables.
    ///
    /// Held here as data rather than laid out by hand so the wording is edited in
    /// one place and the numbering can never disagree with the order on the page.
    /// The validity clause reads <see cref="ValidityDays"/> for the same reason:
    /// the tables page already prints a "valid until" date, and a letter quoting a
    /// different term would contradict the document it introduces.
    /// </summary>
    private static readonly Term[] Terms =
    [
        new("Offer Validity and Price Escalation",
            "These prices are valid for a Contract or Purchase Order coming into force during " +
            "the validity of this offer.",
            [
                "Prices may be subject to revision after that validity date.",
                $"For any variation in quantity, {CompanyShort} reserves the right to revise the pricing and the delivery period.",
                "All unit prices are in QAR, inclusive of customs, transportation and any other charges within Qatar, and apply only to the quantities stated.",
            ])
        {
            Emphasis = $"The offer is valid for {ValidityDays} days from the date of this offer.",
            Numbered = true,
        },

        new("Terms of Payment", null,
            [
                "50% advance payment with the LPO, 40% upon delivery, and the remaining 10% upon completion.",
            ]),

        new("Delivery of Materials", null,
            [
                "Material delivery: within 3–6 days after official confirmation and advance payment.",
                "MOI documentation and approval process: 4–8 weeks.",
                "Project completion: within 8–12 weeks.",
            ]),

        new("Scope", null,
            [
                "Supply of the materials listed in the item descriptions.",
            ]),

        new("Out of Scope", null,
            [
                "Installation, electrical and fibre cabling, and copper cabling for the cameras.",
                "Both-side termination, labelling and camera installation, MOI documentation, and project sign-off.",
                "Anything not mentioned in the scope.",
            ]),

        new("Warranty", null,
            [
                "Cameras and NVR — 2 years.",
                "All other equipment — 1 year.",
                "Physical damage is not covered. We follow the manufacturer's standard warranty against manufacturing defects only.",
            ]),
    ];

    /// <summary>The two clauses that qualify everything above them, so they are set
    /// apart from the numbered list rather than buried as its last bullets.</summary>
    private const string WarrantyVoid =
        "THIS WARRANTY IS VOID IF the device has been damaged by negligence, mishandling, acts of " +
        "third parties, accident, fire, flood, lightning, power surges or outages, or other events, " +
        "or has not been operated in accordance with the operating and installation instructions.";

    private const string VariationNote =
        "Any variation in quantity or design suggested by the client or by MOI-SSD will be calculated " +
        "as a variation and invoiced separately.";

    /// <summary>The Arabic counterpart to <see cref="Terms"/> — same six
    /// clauses, same order, so a reader can follow the numbering across
    /// either language. Held separately rather than translated on the fly:
    /// commercial wording is proofread once here, not machine-translated on
    /// every download.</summary>
    private static readonly Term[] TermsAr =
    [
        new("صلاحية العرض وتغيّر الأسعار",
            "هذه الأسعار سارية لأي عقد أو أمر شراء يصبح نافذاً خلال فترة سريان هذا العرض.",
            [
                "قد تخضع الأسعار للمراجعة بعد تاريخ انتهاء الصلاحية المذكور.",
                $"في حال أي تغيير في الكمية، تحتفظ {CompanyShortAr} بحقها في مراجعة الأسعار ومدة التسليم.",
                "جميع أسعار الوحدات بالريال القطري، وشاملة للرسوم الجمركية والنقل وأي رسوم أخرى داخل قطر، ولا تسري إلا على الكميات المذكورة.",
            ])
        {
            Emphasis = $"هذا العرض سارٍ لمدة {ValidityDays} يوماً من تاريخ هذا العرض.",
            Numbered = true,
        },

        new("شروط الدفع", null,
            [
                "دفعة مقدمة 50% عند استلام أمر الشراء، و40% عند التسليم، والـ10% المتبقية عند إتمام المشروع.",
            ]),

        new("تسليم المواد", null,
            [
                "تسليم المواد: خلال 3 إلى 6 أيام بعد التأكيد الرسمي والدفعة المقدمة.",
                "إجراءات توثيق واعتماد وزارة الداخلية: من 4 إلى 8 أسابيع.",
                "إنجاز المشروع: خلال 8 إلى 12 أسبوعاً.",
            ]),

        new("نطاق العمل", null,
            [
                "توريد المواد المذكورة في أوصاف البنود.",
            ]),

        new("خارج نطاق العمل", null,
            [
                "أعمال التركيب، ومد الكابلات الكهربائية وكابلات الألياف الضوئية، وكابلات النحاس الخاصة بالكاميرات.",
                "تطريف الكابلات من الطرفين، وتوسيم الكاميرات وتركيبها، وتوثيق وزارة الداخلية، وتسليم المشروع النهائي.",
                "أي عمل غير مذكور ضمن نطاق العمل.",
            ]),

        new("الضمان", null,
            [
                "الكاميرات وجهاز التسجيل (NVR) — سنتان.",
                "باقي المعدات — سنة واحدة.",
                "الضمان لا يغطي الأضرار المادية، ونلتزم بالضمان القياسي للشركة المصنّعة ضد عيوب التصنيع فقط.",
            ]),
    ];

    private const string WarrantyVoidAr =
        "يسقط هذا الضمان في حال تعرض الجهاز للتلف نتيجة الإهمال أو سوء الاستخدام أو تدخل أطراف أخرى " +
        "أو حادث أو حريق أو فيضان أو صاعقة أو تذبذب أو انقطاع في التيار الكهربائي أو أي أحداث أخرى، " +
        "أو في حال عدم تشغيله وفق تعليمات التشغيل والتركيب.";

    private const string VariationNoteAr =
        "أي تغيير في الكمية أو التصميم يطلبه العميل أو تطلبه إدارة الأنظمة الأمنية بوزارة الداخلية " +
        "سيُحتسب كتغيير إضافي ويُفوتر بشكل منفصل.";

    /// <inheritdoc/>
    public string DefaultTermsText()
    {
        var lines = new List<string>();
        var number = 0;

        foreach (var term in Terms)
        {
            if (lines.Count > 0) lines.Add("");
            lines.Add($"{++number}. {term.Heading}");
            if (!string.IsNullOrWhiteSpace(term.Body)) lines.Add(term.Body);
            if (!string.IsNullOrWhiteSpace(term.Emphasis)) lines.Add(term.Emphasis);
            lines.AddRange(term.Bullets.Select(b => $"- {b}"));
        }

        lines.Add("");
        lines.Add(WarrantyVoid);
        lines.Add("");
        lines.Add(VariationNote);

        return string.Join('\n', lines);
    }

    /// <inheritdoc/>
    public string DefaultTermsTextArabic()
    {
        var lines = new List<string>();
        var number = 0;

        foreach (var term in TermsAr)
        {
            if (lines.Count > 0) lines.Add("");
            lines.Add($"{++number}. {term.Heading}");
            if (!string.IsNullOrWhiteSpace(term.Body)) lines.Add(term.Body);
            if (!string.IsNullOrWhiteSpace(term.Emphasis)) lines.Add(term.Emphasis);
            lines.AddRange(term.Bullets.Select(b => $"- {b}"));
        }

        lines.Add("");
        lines.Add(WarrantyVoidAr);
        lines.Add("");
        lines.Add(VariationNoteAr);

        return string.Join('\n', lines);
    }

    /// <summary>Matches the "&lt;email&gt;" inside a stored name like "Jane Doe &lt;jane@jamago.qa&gt;",
    /// capturing the whole address.</summary>
    private static readonly Regex EmbeddedEmail =
        new(@"<\s*([^@<>\s]+@[^<>\s]+)\s*>", RegexOptions.Compiled);

    /// <summary>"Jane Doe &lt;jane@jamago.qa&gt;" becomes "Jane Doe": the name alone, no email or brackets.
    /// A stored value that is only an email stays as it is.</summary>
    internal static string? PreparedBy(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var name = EmbeddedEmail.Replace(value, string.Empty).Trim();
        return name.Length > 0 ? name : value.Trim();
    }

    /// <summary>The email inside a stored name like "Jane Doe &lt;jane@jamago.qa&gt;"; null when there is none.</summary>
    internal static string? PreparedByEmail(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : EmbeddedEmail.Match(value) is { Success: true } m ? m.Groups[1].Value : null;

    internal static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    internal static string Date(DateOnly value) =>
        value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>"26th July 2026" — the long form the cover and the letter open
    /// with. The compact "26 Jul 2026" the tables use reads as a filing code,
    /// which is right above a column of figures and wrong under a signature.</summary>
    internal static string LongDate(DateOnly value) =>
        $"{value.Day}{DayOrdinal(value.Day)} {value.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}";

    /// <summary>11th, 12th and 13th break the last-digit rule and have to be
    /// matched before it.</summary>
    private static string DayOrdinal(int day) => day switch
    {
        11 or 12 or 13 => "th",
        _ when day % 10 == 1 => "st",
        _ when day % 10 == 2 => "nd",
        _ when day % 10 == 3 => "rd",
        _ => "th",
    };

    /// <summary>Trims a trailing ".00" so quantities read "12" not "12.00", while
    /// "2.5" keeps its half — cable is measured in metres.</summary>
    internal static string Qty(decimal value) =>
        value == Math.Floor(value)
            ? ((long)value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>"JMG-00004" for the first issue (revision 0); "JMG-00004 · Rev 1", "Rev 2"… after.</summary>
    internal static string NumberWithRevision(BoqPdfModel model) =>
        model.RevisionNumber > 0
            ? $"{model.BoqNumber}  ·  Rev {model.RevisionNumber}"
            : model.BoqNumber;

    public byte[] Generate(BoqPdfModel model)
    {
        DocumentFonts.EnsureRegistered();

        if (model.ShopLayout)
            return Document.Create(container => BoqShopQuotationLayout.Compose(container, model, ComposeDraftStamp))
                .GeneratePdf();

        return Document.Create(container =>
        {
            // Three page definitions, in the order a client reads them: the cover
            // that says who this is for, the letter that states the terms, then the
            // priced tables the letter introduces. The terms letter is skippable
            // (IncludeTermsPage) for a client who already has terms agreed
            // elsewhere; page numbering runs across whichever pages actually
            // render, via QuestPDF's own CurrentPageNumber/TotalPages, so the
            // tables open at "Page 2 of 2" instead of "3 of 3" without any
            // renumbering code here.
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(28);
                page.DefaultTextStyle(x => x.FontSize(9).FontColor(Ink).FontFamily(DocumentFonts.Body));

                // No brand watermark and no page number: a cover that numbers
                // itself reads as a form. The letterhead is part of the cover's
                // own column rather than a page footer, because it follows
                // "Prepared By:" and must sit directly beneath it. The draft
                // stamp is the one mark that still belongs here — the cover is
                // the first thing anyone forwarded this by mistake would see.
                if (model.Watermark) page.Foreground().Element(ComposeDraftStamp);
                page.Content().Element(content => ComposeCover(content, model));
            });

            if (model.IncludeTermsPage)
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(28);
                    page.DefaultTextStyle(x => x.FontSize(9).FontColor(Ink).FontFamily(DocumentFonts.Body));

                    page.Background().Element(ComposeWatermark);
                    if (model.Watermark) page.Foreground().Element(ComposeDraftStamp);
                    page.Header().Element(header => ComposeProposalHeader(header, model));
                    // The commercial offer is a one-page letter. With one language the content shrinks just
                    // enough to fit when long typed terms would spill over — never onto a page of its own for a
                    // few closing lines. English and Arabic together are two full letters, so they may run on.
                    if (model.TermsLanguage == BoqTermsLanguage.Both)
                        page.Content().PaddingTop(10).Element(content => ComposeProposal(content, model));
                    else
                        page.Content().PaddingTop(10).ScaleToFit().Element(content => ComposeProposal(content, model));
                    page.Footer().Element(footer => ComposeFooter(footer, model));
                });

            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(28);
                page.DefaultTextStyle(x => x.FontSize(9).FontColor(Ink).FontFamily(DocumentFonts.Body));

                page.Background().Element(ComposeWatermark);
                if (model.Watermark) page.Foreground().Element(ComposeDraftStamp);
                page.Header().Element(header => ComposeHeader(header, model));
                page.Content().PaddingTop(10).Element(content => ComposeContent(content, model));
                page.Footer().Element(footer => ComposeFooter(footer, model));
            });
        }).GeneratePdf();
    }

    // ===== Page 1: cover =====

    /// <summary>
    /// The mark and the QR, on the line every proposal page opens with.
    ///
    /// Shared by the cover and the letter so the two sit at identical heights —
    /// laid out separately they drifted by a few points, which reads as a
    /// printing fault rather than a design.
    /// </summary>
    private static void ComposeProposalCorners(IContainer container)
    {
        container.Row(row =>
        {
            if (LogoBytes.Length > 0)
                row.ConstantItem(140).AlignMiddle().Image(LogoBytes).FitWidth();
            else
                row.ConstantItem(140).AlignMiddle().Text(CompanyName)
                    .FontSize(12).Bold().FontColor(Brand);

            row.RelativeItem();

            if (QrBytes.Length > 0)
                row.ConstantItem(52).AlignTop().Image(QrBytes).FitWidth();
        });
    }

    private static void ComposeCover(IContainer container, BoqPdfModel model)
    {
        container.Column(column =>
        {
            column.Item().Element(ComposeProposalCorners);

            // Ref no stands alone above the title, centred, the way the trade
            // sets a proposal cover.
            column.Item().PaddingTop(52).AlignCenter().Text(text =>
            {
                text.Span("Ref No: ").FontSize(11).FontColor(InkSoft);
                text.Span(NumberWithRevision(model)).FontSize(11).Bold().FontColor(Ink);
            });

            // Boxed rather than merely bold: the rule around it is what makes
            // this read as the document's title and not as another heading.
            column.Item().PaddingTop(26).AlignCenter().Border(1.2f).BorderColor(Ink)
                .PaddingVertical(9).PaddingHorizontal(34)
                .Text("COMMERCIAL PROPOSAL")
                .FontSize(14).Bold().FontColor(Ink);

            column.Item().PaddingTop(26).AlignCenter().Width(330)
                .Element(panel => ComposeCoverPanel(panel, model));

            column.Item().PaddingTop(44).Text("Prepared By:")
                .FontSize(10).Bold().Italic().Underline().FontColor(Accent);

            column.Item().PaddingTop(10).Element(ComposeCoverCompany);
        });
    }

    /// <summary>
    /// Prepared For / Project Title / Date of Submission, stacked and centred on
    /// a tinted panel, each pair split by a rule.
    ///
    /// Label above value rather than beside it: the three values are of very
    /// different lengths, and a label column wide enough for "Date of Submission"
    /// left the short ones stranded against a column of white.
    /// </summary>
    private static void ComposeCoverPanel(IContainer container, BoqPdfModel model)
    {
        container.Background(PanelBg).PaddingVertical(16).PaddingHorizontal(18).Column(column =>
        {
            CoverPair(column, "Prepared For:", CoverClient(model));

            column.Item().PaddingVertical(11).Height(1).Background(Accent);

            CoverPair(column, "Project Title:", model.ProjectName.ToUpperInvariant());

            column.Item().PaddingVertical(11).Height(1).Background(Accent);

            column.Item().AlignCenter().Text(text =>
            {
                text.Span("Date of Submission: ").FontSize(9.5f).FontColor(InkSoft);
                text.Span(LongDate(model.IssueDate)).FontSize(9.5f).Bold().FontColor(Ink);
            });
        });
    }

    private static void CoverPair(ColumnDescriptor column, string label, string value)
    {
        column.Item().AlignCenter().Text(label).FontSize(9.5f).FontColor(InkSoft);
        column.Item().PaddingTop(4).AlignCenter().Text(value)
            .FontSize(11.5f).Bold().FontColor(Ink);
    }

    /// <summary>The client and where they are, on one line — "Bahzat Group, Doha
    /// – Qatar". The location is dropped rather than printed empty when a BOQ
    /// never recorded one.</summary>
    internal static string CoverClient(BoqPdfModel model)
    {
        var parts = new[] { model.ClientName, model.SiteLocation }
            .Where(part => !string.IsNullOrWhiteSpace(part));

        var joined = string.Join(", ", parts);
        return string.IsNullOrWhiteSpace(joined) ? "—" : joined;
    }

    /// <summary>The mark beside the contact block, as a letterhead sets it — the
    /// logo carries the identity and the lines beside it carry the detail, rather
    /// than the name being repeated as text next to its own logo.</summary>
    private static void ComposeCoverCompany(IContainer container)
    {
        container.Row(row =>
        {
            if (LogoBytes.Length > 0)
                row.ConstantItem(120).AlignTop().PaddingTop(2).Image(LogoBytes).FitWidth();

            row.ConstantItem(14);

            row.RelativeItem().Column(column =>
            {
                column.Item().Text(CompanyName)
                    .FontSize(12).Bold().FontColor(BrandStrong);
                column.Item().PaddingTop(1).Text(CompanyTagline)
                    .FontSize(8.5f).Italic().FontColor(Accent);

                column.Item().PaddingTop(7).Text(CompanyAddress)
                    .FontSize(8.5f).FontColor(InkSoft);
                column.Item().Text(CompanyCity)
                    .FontSize(8.5f).FontColor(InkSoft);

                column.Item().PaddingTop(6);
                ContactRow(column, "Telephone", CompanyPhone1, false);
                ContactRow(column, "", CompanyPhone2, false);
                ContactRow(column, "", CompanyPhone3, false);
                ContactRow(column, "Email", CompanyEmail, true);
                ContactRow(column, "Website", CompanyWebsite, true);
            });
        });
    }

    /// <summary>One "Label : value" line, colons aligned down a fixed track so the
    /// values form a column. An empty label continues the row above it — the
    /// second and third phone numbers belong to "Telephone" and repeating the word
    /// three times would say nothing.</summary>
    private static void ContactRow(ColumnDescriptor column, string label, string value, bool link)
    {
        column.Item().PaddingTop(1).Row(row =>
        {
            row.ConstantItem(58).Text(label).FontSize(8.5f).FontColor(InkSoft);
            row.ConstantItem(8).Text(label.Length > 0 ? ":" : "").FontSize(8.5f).FontColor(InkSoft);

            var text = row.RelativeItem().Text(value).FontSize(8.5f);
            if (link) text.Bold().FontColor(Brand).Underline();
            else text.FontColor(Ink);
        });
    }

    // ===== Page 2: the commercial offer =====

    /// <summary>The same mark-and-QR line the cover opens with, so the two pages
    /// read as one letterhead. The ref sits under it rather than beside the logo,
    /// which is where the QR now is.</summary>
    private static void ComposeProposalHeader(IContainer container, BoqPdfModel model)
    {
        container.Column(column =>
        {
            column.Item().Element(ComposeProposalCorners);

            column.Item().PaddingTop(6).Text(text =>
            {
                text.Span("Ref No: ").FontSize(9).FontColor(InkSoft);
                text.Span(NumberWithRevision(model)).FontSize(9).Bold().FontColor(Ink);
            });

            column.Item().PaddingTop(8).Height(2).Background(Brand);
        });
    }

    private static void ComposeProposal(IContainer container, BoqPdfModel model)
    {
        container.Column(column =>
        {
            // Addressee on the left and the date on the right, on the same lines — the letter is
            // meant to fit one page, and a date alone on its own line costs a line for nothing.
            column.Item().Row(row =>
            {
                row.RelativeItem().Column(to =>
                {
                    to.Item().Text(CoverClient(model)).FontSize(10.5f).Bold().FontColor(Ink);
                    to.Item().Text("Procurement Department").FontSize(9).FontColor(InkSoft);
                });
                row.AutoItem().PaddingLeft(12).Text(LongDate(model.IssueDate)).FontSize(9).FontColor(InkSoft);
            });

            column.Item().PaddingTop(8).Element(subject => ComposeSubject(subject, model));

            column.Item().PaddingTop(8).Text("Dear Sir / Madam,")
                .FontSize(9.5f).Bold().FontColor(Ink);

            column.Item().PaddingTop(4).Text(
                    "With reference to the above subject, and to the requirements stated in your " +
                    "request, we are pleased to submit our priced commercial offer with the scope " +
                    "of work set out below.")
                .FontSize(9).FontColor(InkSoft).LineHeight(1.28f);

            // English and Arabic are independent blocks, not columns beside
            // each other: the terms text is long freeform prose once someone
            // has typed their own wording, and two such blocks side by side
            // would each be squeezed into half the page width. Both prints
            // as English in full, then Arabic in full, exactly like reading
            // two separate letters — QuestPDF spills onto an extra page on
            // its own if the combined text runs long.
            if (model.TermsLanguage != BoqTermsLanguage.Arabic)
                column.Item().Element(x => ComposeTermsEnglish(x, model));

            if (model.TermsLanguage == BoqTermsLanguage.Both)
            {
                column.Item().PaddingTop(12).ContentFromRightToLeft().AlignRight()
                    .Text("الشروط والأحكام")
                    .FontFamily(DocumentFonts.Arabic).FontSize(10.5f).Bold().FontColor(Brand);
                column.Item().PaddingTop(3).PaddingBottom(2).Height(1).Background(PanelBorder);
            }

            if (model.TermsLanguage != BoqTermsLanguage.English)
                column.Item().Element(x => ComposeTermsArabic(x, model));

            column.Item().PaddingTop(10).Text("Yours faithfully,")
                .FontSize(9).FontColor(InkSoft);
            // Who signs it, as label / value pairs: Name, Email, Designation (from their profile).
            var signedBy = PreparedBy(model.PreparedByName);
            if (signedBy is null)
            {
                column.Item().PaddingTop(3).Text(CompanyName).FontSize(9.5f).Bold().FontColor(Ink);
            }
            else
            {
                var email = PreparedByEmail(model.PreparedByName);
                column.Item().PaddingTop(3).Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(62);
                        c.RelativeColumn();
                    });

                    void Row(string label, string value, bool strong = false)
                    {
                        table.Cell().PaddingVertical(1).Text(label + ":").FontSize(9).FontColor(Muted);
                        var text = table.Cell().PaddingVertical(1).Text(value).FontSize(9.5f).FontColor(Ink);
                        if (strong) text.Bold();
                    }

                    Row("Name", signedBy, strong: true);
                    if (email is not null) Row("Email", email);
                    if (!string.IsNullOrWhiteSpace(model.PreparedByDesignation)) Row("Designation", model.PreparedByDesignation);
                });
            }
            column.Item().PaddingTop(3).Text(CompanyName).FontSize(8.5f).FontColor(Muted);
        });
    }

    /// <summary>The English terms block — this quotation's own wording if it
    /// has any, otherwise the standard six clauses. Split out of
    /// <c>ComposeProposal</c> so "Both" can call it and the Arabic block in
    /// sequence without duplicating the standard-vs-override branch.</summary>
    private static void ComposeTermsEnglish(IContainer container, BoqPdfModel model)
    {
        container.Column(column =>
        {
            if (string.IsNullOrWhiteSpace(model.TermsOverride))
            {
                var number = 0;
                foreach (var term in Terms)
                    column.Item().PaddingTop(7).Element(x => ComposeTerm(x, ++number, term));

                column.Item().PaddingTop(8).Border(1).BorderColor(PanelBorder).PaddingVertical(6).PaddingHorizontal(9).Column(inner =>
                {
                    inner.Item().Text(WarrantyVoid)
                        .FontSize(7.8f).FontColor(Muted).LineHeight(1.35f);
                    inner.Item().PaddingTop(4).Text(VariationNote)
                        .FontSize(7.8f).FontColor(Muted).LineHeight(1.35f);
                });
            }
            else
            {
                // This quotation's own wording, typed by staff over the
                // pre-filled default — a 30% advance instead of the usual
                // 50%, say. Light formatting only: "1. " headings go bold,
                // "- " lines get a bullet, everything else is a paragraph.
                // There is no further structure to trust once someone has
                // been free to edit the text.
                column.Item().PaddingTop(6).Element(x => ComposeFreeformTerms(x, model.TermsOverride));
            }
        });
    }

    /// <summary>The Arabic mirror of <see cref="ComposeTermsEnglish"/> — same
    /// standard-vs-override branch, reading <see
    /// cref="BoqPdfModel.TermsOverrideAr"/> and falling back to <see
    /// cref="TermsAr"/> instead of their English counterparts.</summary>
    private static void ComposeTermsArabic(IContainer container, BoqPdfModel model)
    {
        container.Column(column =>
        {
            if (string.IsNullOrWhiteSpace(model.TermsOverrideAr))
            {
                var number = 0;
                foreach (var term in TermsAr)
                    column.Item().PaddingTop(7).Element(x => ComposeTermArabic(x, ++number, term));

                column.Item().PaddingTop(8).Border(1).BorderColor(PanelBorder).PaddingVertical(6).PaddingHorizontal(9).Column(inner =>
                {
                    inner.Item().ContentFromRightToLeft().AlignRight().Text(WarrantyVoidAr)
                        .FontFamily(DocumentFonts.Arabic).FontSize(7.8f).FontColor(Muted).LineHeight(1.5f);
                    inner.Item().PaddingTop(4).ContentFromRightToLeft().AlignRight().Text(VariationNoteAr)
                        .FontFamily(DocumentFonts.Arabic).FontSize(7.8f).FontColor(Muted).LineHeight(1.5f);
                });
            }
            else
            {
                column.Item().PaddingTop(6).Element(x => ComposeFreeformTermsArabic(x, model.TermsOverrideAr));
            }
        });
    }

    /// <summary>A numbered heading, e.g. "2. Terms of Payment" — <see
    /// cref="DefaultTermsText"/>'s own format, so the pre-filled default
    /// round-trips through an edit and still renders with its headings bold.</summary>
    private static readonly Regex NumberedHeading = new(@"^\d+\.\s+\S", RegexOptions.Compiled);

    /// <summary>Renders whatever staff typed over the pre-filled default terms
    /// text — no structure to trust beyond two conventions carried over from
    /// <see cref="DefaultTermsText"/>: a line starting "N. " is a heading, one
    /// starting "- " is a bullet. Everything else is a plain paragraph, and a
    /// blank line is just spacing.</summary>
    private static void ComposeFreeformTerms(IContainer container, string text)
    {
        container.Column(column =>
        {
            foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;

                if (NumberedHeading.IsMatch(line))
                    column.Item().PaddingTop(6).Text(line)
                        .FontSize(9.5f).Bold().FontColor(BrandStrong);
                else if (line.StartsWith("- ", StringComparison.Ordinal))
                    column.Item().PaddingTop(2).PaddingLeft(16).Row(row =>
                    {
                        row.ConstantItem(14).Text("•").FontSize(8.6f).LineHeight(1.25f).FontColor(Accent);
                        row.RelativeItem().Text(line[2..].Trim())
                            .FontSize(8.6f).FontColor(InkSoft).LineHeight(1.25f);
                    });
                else
                    column.Item().PaddingTop(2).PaddingLeft(16).Text(line)
                        .FontSize(8.6f).FontColor(InkSoft).LineHeight(1.25f);
            }
        });
    }

    /// <summary>The Arabic mirror of <see cref="ComposeFreeformTerms"/> — same
    /// two conventions ("N. " heading, "- " bullet), same paragraph fallback,
    /// laid out right-to-left with the Arabic font instead.</summary>
    private static void ComposeFreeformTermsArabic(IContainer container, string text)
    {
        container.Column(column =>
        {
            foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;

                if (NumberedHeading.IsMatch(line))
                    column.Item().PaddingTop(6).ContentFromRightToLeft().AlignRight().Text(line)
                        .FontFamily(DocumentFonts.Arabic).FontSize(9.5f).Bold().FontColor(BrandStrong);
                else if (line.StartsWith("- ", StringComparison.Ordinal))
                    column.Item().PaddingTop(2).PaddingRight(16).ContentFromRightToLeft().Row(row =>
                    {
                        row.ConstantItem(14).AlignRight().Text("•").FontSize(8.6f).LineHeight(1.4f).FontColor(Accent);
                        row.RelativeItem().AlignRight().Text(line[2..].Trim())
                            .FontFamily(DocumentFonts.Arabic).FontSize(8.6f).FontColor(InkSoft).LineHeight(1.4f);
                    });
                else
                    column.Item().PaddingTop(2).PaddingRight(16).ContentFromRightToLeft().AlignRight().Text(line)
                        .FontFamily(DocumentFonts.Arabic).FontSize(8.6f).FontColor(InkSoft).LineHeight(1.4f);
            }
        });
    }

    /// <summary>Project title and subject, aligned on their colons the way the
    /// rest of the trade writes them.</summary>
    private static void ComposeSubject(IContainer container, BoqPdfModel model)
    {
        container.Column(column =>
        {
            SubjectRow(column, "Project Title", model.ProjectName);
            SubjectRow(column, "Subject", "Priced / Commercial Offer");
        });
    }

    private static void SubjectRow(ColumnDescriptor column, string label, string value)
    {
        column.Item().PaddingTop(2).Row(row =>
        {
            row.ConstantItem(86).Text(label).FontSize(9).FontColor(Muted);
            row.ConstantItem(10).Text(":").FontSize(9).FontColor(Muted);
            row.RelativeItem().Text(value).FontSize(9).Bold().FontColor(Ink);
        });
    }

    private static void ComposeTerm(IContainer container, int number, Term term)
    {
        container.Column(column =>
        {
            column.Item().Text($"{number}.  {term.Heading}")
                .FontSize(9.5f).Bold().FontColor(BrandStrong);

            if (!string.IsNullOrWhiteSpace(term.Body))
                column.Item().PaddingTop(2).PaddingLeft(16).Text(term.Body)
                    .FontSize(8.6f).FontColor(InkSoft).LineHeight(1.25f);

            if (!string.IsNullOrWhiteSpace(term.Emphasis))
                column.Item().PaddingTop(3).PaddingLeft(16).Text(term.Emphasis)
                    .FontSize(8.8f).Bold().FontColor(Ink).LineHeight(1.25f);

            var item = 0;
            foreach (var bullet in term.Bullets)
            {
                var marker = term.Numbered ? $"{++item}." : "•";

                column.Item().PaddingTop(2).PaddingLeft(term.Numbered ? 28 : 16).Row(row =>
                {
                    // Marker in its own track, so a line that wraps aligns under
                    // its own text rather than back under the dot.
                    row.ConstantItem(14).Text(marker).FontSize(8.6f).LineHeight(1.25f)
                        .FontColor(term.Numbered ? InkSoft : Accent);
                    row.RelativeItem().Text(bullet)
                        .FontSize(8.6f).FontColor(InkSoft).LineHeight(1.25f);
                });
            }
        });
    }

    /// <summary>The Arabic mirror of <see cref="ComposeTerm"/> — same shape
    /// (heading, optional body, optional emphasis, bullets), read from a
    /// separate <see cref="Term"/> instance rather than translating the
    /// English one, laid out right-to-left with the Arabic font.</summary>
    private static void ComposeTermArabic(IContainer container, int number, Term term)
    {
        container.Column(column =>
        {
            column.Item().ContentFromRightToLeft().AlignRight().Text($"{number}.  {term.Heading}")
                .FontFamily(DocumentFonts.Arabic).FontSize(9.5f).Bold().FontColor(BrandStrong);

            if (!string.IsNullOrWhiteSpace(term.Body))
                column.Item().PaddingTop(2).PaddingRight(16).ContentFromRightToLeft().AlignRight()
                    .Text(term.Body)
                    .FontFamily(DocumentFonts.Arabic).FontSize(8.6f).FontColor(InkSoft).LineHeight(1.4f);

            if (!string.IsNullOrWhiteSpace(term.Emphasis))
                column.Item().PaddingTop(3).PaddingRight(16).ContentFromRightToLeft().AlignRight()
                    .Text(term.Emphasis)
                    .FontFamily(DocumentFonts.Arabic).FontSize(8.8f).Bold().FontColor(Ink).LineHeight(1.4f);

            var item = 0;
            foreach (var bullet in term.Bullets)
            {
                var marker = term.Numbered ? $"{++item}." : "•";

                column.Item().PaddingTop(2).PaddingRight(term.Numbered ? 28 : 16)
                    .ContentFromRightToLeft().Row(row =>
                {
                    // Right to left, the first item sits on the right: the marker, then its text beside it.
                    row.ConstantItem(14).AlignRight().Text(marker).FontSize(8.6f).LineHeight(1.4f)
                        .FontColor(term.Numbered ? InkSoft : Accent);
                    row.RelativeItem().AlignRight().Text(bullet)
                        .FontFamily(DocumentFonts.Arabic).FontSize(8.6f).FontColor(InkSoft).LineHeight(1.4f);
                });
            }
        });
    }

    private static void ComposeHeader(IContainer container, BoqPdfModel model)
    {
        // Full letterhead on the first priced page only; the pages after it get a
        // slim strip so the items, not the logo, fill the page.
        container.Column(outer =>
        {
            outer.Item().ShowOnce().Element(x => ComposeFullHeader(x, model));
            outer.Item().SkipOnce().Element(x => ComposeSlimHeader(x, model));
        });
    }

    private static void ComposeSlimHeader(IContainer container, BoqPdfModel model)
    {
        container.Column(column =>
        {
            column.Item().Row(row =>
            {
                if (LogoBytes.Length > 0)
                    row.ConstantItem(84).AlignMiddle().Image(LogoBytes).FitWidth();
                else
                    row.RelativeItem().Text("JAMA GO").FontSize(12).Bold().FontColor(Brand);

                row.RelativeItem().AlignRight().AlignMiddle().Text(text =>
                {
                    text.Span("QUOTATION   ").FontSize(10).Bold().FontColor(BrandStrong);
                    text.Span(NumberWithRevision(model)).FontSize(9).Bold().FontColor(Ink);
                });
            });

            column.Item().PaddingTop(5).Height(1.5f).Background(Brand);

        });
    }

    private static void ComposeFullHeader(IContainer container, BoqPdfModel model)
    {
        container.Column(column =>
        {
            column.Item().Row(row =>
            {
                if (LogoBytes.Length > 0)
                    row.ConstantItem(150).AlignMiddle().Image(LogoBytes).FitWidth();
                else
                    row.RelativeItem().Text("JAMA GO").FontSize(20).Bold().FontColor(Brand);

                row.RelativeItem().AlignRight().Column(right =>
                {
                    right.Item().Text("QUOTATION")
                        .FontSize(24).Bold().FontColor(BrandStrong);
                    // No status line: a quote handed to a client is the
                    // offer itself. "DRAFT" is our workflow, not their concern.
                    right.Item().PaddingTop(3).Text(text =>
                    {
                        text.Span("Quotation no  ").FontSize(9).FontColor(Muted);
                        text.Span(NumberWithRevision(model)).FontSize(12).Bold().FontColor(Ink);
                    });
                });
            });

            column.Item().PaddingTop(10).Height(3).Background(Brand);
        });
    }

    private static void ComposeContent(IContainer container, BoqPdfModel model)
    {
        container.Column(column =>
        {
            column.Item().Element(x => ComposeDetails(x, model));

            // One continuous table for every section, not a table per section: the
            // column titles repeat once at the top of each page instead of above
            // every section, and a short section no longer leaves a gap behind it.
            column.Item().PaddingTop(10).Element(x => ComposeItems(x, model));

            // The total and anything beside it print whole, never cut across two
            // pages. Short notes sit beside the total; longer ones get the full
            // width below it, also kept whole while they fit on one page.
            var notes = model.Notes?.Trim();
            var notesBeside = !string.IsNullOrEmpty(notes) && ShortNotes(notes);
            column.Item().PaddingTop(10).ShowEntire()
                .Element(x => ComposeTotal(x, model, notesBeside ? notes : null));

            if (!string.IsNullOrEmpty(notes) && !notesBeside)
            {
                var block = column.Item().PaddingTop(12);
                (notes.Length <= 2500 ? block.ShowEntire() : block).Element(x => ComposeNotes(x, notes));
            }

        });
    }

    /// <summary>
    /// Who the quote is for and what it covers, as a full-width table.
    ///
    /// Two label/value pairs per row rather than one column down the right: six
    /// short values stacked in half the page left the other half blank and forced
    /// the longest of them to wrap. Client facts run down the left, document
    /// facts down the right.
    ///
    /// It sits in the content rather than the page header so it prints once. On a
    /// quote that runs to a second page, repeating the client's phone number
    /// above every table costs a third of the page and tells nobody anything.
    /// </summary>
    private static void ComposeDetails(IContainer container, BoqPdfModel model)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(94);   // label
                columns.RelativeColumn(1);    // value
                columns.ConstantColumn(94);   // label
                // Slightly wider: "Prepared by" carries a name and an email.
                columns.RelativeColumn(1.15f);
            });

            DetailPair(table, "To", model.ClientName, "Date", Date(model.IssueDate));
            DetailPair(table, "Project", model.ProjectName, "Location", model.SiteLocation);
            DetailPair(table, "Contact number", model.ContactNumber, "Prepared by", PreparedBy(model.PreparedByName));

            // Spans the remaining three columns: the date alone means nothing
            // without the term beside it, and the two must not be split apart.
            DetailLabel(table.Cell(), "Valid until");
            DetailCell(table.Cell().ColumnSpan(3)).Text(text =>
            {
                text.Span(Date(model.IssueDate.AddDays(ValidityDays)))
                    .FontSize(9).Bold().FontColor(Accent);
                text.Span($"     Valid for {ValidityDays} days (2 weeks) from the date above.")
                    .FontSize(8).FontColor(Muted);
            });
        });
    }

    private static void DetailPair(
        TableDescriptor table,
        string leftLabel,
        string? leftValue,
        string rightLabel,
        string? rightValue)
    {
        DetailLabel(table.Cell(), leftLabel);
        DetailValue(table.Cell(), leftValue);
        DetailLabel(table.Cell(), rightLabel);
        DetailValue(table.Cell(), rightValue);
    }

    /// <summary>Background BEFORE the cell chain: applied after the padding it
    /// tints only the text box, leaving a short bar floating in the cell.</summary>
    private static void DetailLabel(IContainer container, string label) =>
        DetailCell(container.Background(PanelBg))
            .Text(label.ToUpperInvariant())
            .FontSize(6.8f).Bold().FontColor(Muted).LetterSpacing(0.08f);

    /// <summary>An empty value still prints its label with a dash, so a missing
    /// contact number reads as "not given" rather than as a field the document
    /// never had. No fill: the watermark shows through these cells.</summary>
    private static void DetailValue(IContainer container, string? value) =>
        DetailCell(container)
            .Text(string.IsNullOrWhiteSpace(value) ? "\u2014" : value)
            .FontSize(9).Bold().FontColor(Ink);

    private static IContainer DetailCell(IContainer container) =>
        container.Border(1).BorderColor(PanelBorder)
            .PaddingVertical(6).PaddingHorizontal(9)
            .AlignMiddle();

    /// <summary>The Image column only prints when some line has a photo. A
    /// column of dashes cost 44pt of width, and that width squeezed the
    /// description into three or four lines per item.</summary>
    private static bool ShowImages(BoqPdfModel model) =>
        model.Sections.Any(s => s.Lines.Any(l => l.Image is { Length: > 0 }));

    /// <summary>Same widths for the column titles and every section's rows, so
    /// separate tables still line up as one. A4 less 28pt margins = 539pt.</summary>
    private static void ItemColumns(TableDescriptor table, bool showImages) =>
        table.ColumnsDefinition(columns =>
        {
            // Narrow fixed columns so the description gets the room: with photos
            // it was 117pt wide and one camera's specs ran a whole page tall.
            columns.ConstantColumn(26);   // s.no
            columns.ConstantColumn(46);   // brand
            if (showImages) columns.ConstantColumn(40);   // image
            columns.ConstantColumn(40);   // type
            columns.ConstantColumn(58);   // model
            columns.RelativeColumn(1);    // description
            columns.ConstantColumn(32);   // unit — wide enough for "Point"
            columns.ConstantColumn(22);   // qty
            columns.ConstantColumn(50);   // unit price
            // Sized for a bold seven-figure section total.
            columns.ConstantColumn(64);   // total
        });

    /// <summary>The column titles. Printed once above the first section and
    /// again under the slim header of every later page.</summary>
    private static void ComposeItemTitles(IContainer container, bool showImages)
    {
        container.Table(table =>
        {
            ItemColumns(table, showImages);
            HeaderCell(table.Cell(), "S.No", HAlign.Center);
            HeaderCell(table.Cell(), "Brand", HAlign.Left);
            if (showImages) HeaderCell(table.Cell(), "Image", HAlign.Center);
            HeaderCell(table.Cell(), "Type", HAlign.Center);
            HeaderCell(table.Cell(), "Model", HAlign.Center);
            HeaderCell(table.Cell(), "Description", HAlign.Center);
            HeaderCell(table.Cell(), "Unit", HAlign.Center);
            HeaderCell(table.Cell(), "Qty", HAlign.Center);
            HeaderCell(table.Cell(), "Unit Price", HAlign.Right);
            HeaderCell(table.Cell(), "Total Amount", HAlign.Right);
        });
    }

    private static void ComposeItems(IContainer container, BoqPdfModel model)
    {
        var showImages = ShowImages(model);

        // Decoration: the column titles repeat at the top of every page the items
        // run onto, and only those pages — not a last page that holds only the
        // total and the notes.
        container.Decoration(decoration =>
        {
            decoration.Before().Element(x => ComposeItemTitles(x, showImages));
            decoration.Content().Column(column => ComposeSections(column, model, showImages));
        });
    }

    private static void ComposeSections(ColumnDescriptor column, BoqPdfModel model, bool showImages)
    {
        {
            var first = true;
            var number = 0;
            foreach (var section in model.Sections)
            {
                var firstNumber = section.Lines.Count > 0 ? ++number : number;
                // The band and the section's first item travel together, so a
                // band never sits alone at the foot of a page.
                column.Item().PaddingTop(first ? 0 : 6).ShowEntire().Column(head =>
                {
                    head.Item().Element(x => ComposeSectionBand(x, section));
                    head.Item().Table(table =>
                    {
                        ItemColumns(table, showImages);
                        if (section.Lines.Count > 0)
                            ComposeLine(table, section.Lines[0], firstNumber, false, showImages);
                    });
                });

                first = false;
                if (section.Lines.Count == 0) continue;

                // One table per item so an item is never split across two pages,
                // leaving its last spec lines alone at the top of the next one.
                for (var i = 1; i < section.Lines.Count; i++)
                {
                    var line = section.Lines[i];
                    var shaded = i % 2 == 1;
                    var lineNumber = ++number;
                    column.Item().ShowEntire().Table(table =>
                    {
                        ItemColumns(table, showImages);
                        ComposeLine(table, line, lineNumber, shaded, showImages);
                    });
                }

            }
        }
    }

    private static void ComposeSectionBand(IContainer container, BoqPdfSection section)
    {
        container.Background(SectionBg)
            .PaddingVertical(5).PaddingHorizontal(8)
            .Row(row =>
            {
                // Equal side tracks keep the title dead centre of the band,
                // however long the item count beside it runs.
                row.ConstantItem(50);
                row.RelativeItem().AlignCenter().Text(text =>
                {
                    text.Span($"{section.Number}.  ").FontSize(9).Bold().FontColor(Brand);
                    text.Span(section.Title).FontSize(9).Bold().FontColor(BrandStrong);
                });
                var count = section.Lines.Count;
                row.ConstantItem(50).AlignRight().AlignMiddle().Text(count == 1 ? "1 item" : $"{count} items")
                    .FontSize(7).FontColor(Muted);
            });
    }

    private static void ComposeLine(TableDescriptor table, BoqPdfLine line, int number, bool shaded, bool showImages)
    {
        // Every cell is centred top-to-bottom (see Body), and every row keeps the
        // same ten cells, so the columns line up from the first row to the last.
        var mediaHeight = showImages ? MediaBoxHeight : BrandBoxHeight;

        // One running number through the whole quotation: 1, 2, 3 … (not 1.1, 1.2).
        Body(table.Cell(), shaded).AlignCenter().Text(number.ToString()).FontSize(7.5f).FontColor(Muted);

        if (BrandMark(line.Brand) is { } mark)
            // FitArea: a wide wordmark just gets smaller rather than overflowing.
            Body(table.Cell(), shaded).Height(BrandBoxHeight).AlignMiddle()
                .Height(12).AlignLeft().Image(mark).FitArea();
        else
            // A brand typed as text can be wider than the column ("Customized").
            // ScaleToFit shrinks it to fit the box; without it the text overflowed
            // the fixed height and the whole PDF failed to build.
            Body(table.Cell(), shaded).Height(BrandBoxHeight).AlignMiddle()
                .AlignLeft().ScaleToFit().Text(Dash(line.Brand)).FontSize(7.5f).FontColor(InkSoft);

        if (showImages)
        {
            // Fixed box: every row shows the same size picture.
            var photo = Body(table.Cell(), shaded).AlignCenter().Height(mediaHeight).Width(mediaHeight).AlignMiddle();
            if (line.Image is { Length: > 0 })
                photo.AlignCenter().Image(line.Image).FitArea();
            else
                photo.AlignCenter().Text(EmDash).FontSize(8).FontColor(Muted);
        }

        // A service line ("Installation, Configuration & Camera Alignment")
        // carries a sentence in Type and Model where a camera has a short type
        // and a model number. The sentence goes to Description; Type shows the
        // short name ("Service"); Model stays blank — it is not a model number.
        var longType = TooLongFor(line.Type, 11);
        // A code ("DH-IPC-HFW4241T-ZAS-Qatar", "MP RT 2K S", "HPK-SPRLKT") always
        // prints in the Model column, wrapping if it must; only sentences and
        // plain words move to Description.
        var code = LooksLikeModelCode(line.ModelNo);
        // Plain words that the description already says ("Civil works") are not a model.
        var wordyModel = !code && !string.IsNullOrWhiteSpace(line.ModelNo) && !line.ModelNo.Any(char.IsDigit)
            && Mentions($"{line.Description} {line.Type} {line.ItemName}", line.ModelNo);
        var longModel = (!code && TooLongFor(line.ModelNo, 20)) || wordyModel;
        var noModel = longModel || string.IsNullOrWhiteSpace(line.ModelNo);
        // A generic name ("Service") with a description: the description is what
        // the client reads, so it becomes the title.
        var genericName = line.ItemName.Trim().Length <= 12 && !line.ItemName.Any(char.IsDigit)
            && !string.IsNullOrWhiteSpace(line.Description) && noModel;
        var service = longType || longModel || genericName;

        var typeText = longType
            ? (line.ItemName.Trim().Length <= 12 ? line.ItemName.Trim() : null)
            : line.Type;
        Body(table.Cell(), shaded).AlignCenter().Text(Dash(Printable(typeText))).AlignCenter().FontSize(7.5f).FontColor(InkSoft);

        var modelCell = Body(table.Cell(), shaded).AlignCenter();
        if (!noModel)
            // Long codes a little smaller so they wrap onto fewer lines.
            modelCell.Text(Printable(line.ModelNo!.Trim())!).AlignCenter()
                .FontSize(line.ModelNo.Trim().Length > 18 ? 6.2f : 7f).FontColor(InkSoft);

        var title = service
            ? new[] { line.Description, longType ? line.Type : null, longModel ? line.ModelNo : null }
                .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim() ?? line.ItemName
            : line.ItemName;

        Body(table.Cell(), shaded).AlignCenter().Column(cell =>
        {
            cell.Item().AlignCenter().Text(Printable(title)).AlignCenter().FontSize(8f).FontColor(Ink);

            string? detail;
            if (service)
            {
                // Anything the title does not already say.
                var extra = new[] { line.Description, longType ? line.Type : null, longModel ? line.ModelNo : null,
                        typeText is null ? line.ItemName : null }
                    .Where(x => !string.IsNullOrWhiteSpace(x) && !Mentions(title, x!))
                    .Select(x => Printable(x!.Trim())!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                detail = extra.Count > 0 ? string.Join("  ·  ", extra) : null;
            }
            else
                detail = Printable(line.Description);

            if (!string.IsNullOrWhiteSpace(detail))
                cell.Item().PaddingTop(1).AlignCenter().Text(detail).AlignCenter()
                    .FontSize(6.5f).LineHeight(1.1f).FontColor(Muted);

            // Right-to-left on the cell, not the string, so Arabic punctuation
            // lands on the correct end.
            if (!string.IsNullOrWhiteSpace(line.DescriptionAr))
                cell.Item().PaddingTop(1).AlignCenter()
                    .ContentFromRightToLeft()
                    .Text(line.DescriptionAr!).AlignCenter()
                    .FontFamily(DocumentFonts.Arabic)
                    .FontSize(7f).FontColor(Muted);
        });

        Body(table.Cell(), shaded).AlignCenter().Text(Unit(line.Uom)).FontSize(7.5f).FontColor(InkSoft);
        Body(table.Cell(), shaded).AlignCenter().Text(Qty(line.Quantity)).FontSize(8f);
        Body(table.Cell(), shaded).AlignRight().Text(Money(line.UnitRate)).FontSize(8f);
        Body(table.Cell(), shaded).AlignRight().Text(Money(line.LineTotal)).FontSize(8f).Bold();
    }

    /// <summary>
    /// Full-width forms (＞, ＝, （ …) pasted from Chinese spec sheets are not in
    /// the document font and printed as empty boxes; they print as their
    /// ordinary ASCII twins instead.
    /// </summary>
    internal static string? Printable(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        var chars = value.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] is >= '\uFF01' and <= '\uFF5E') chars[i] = (char)(chars[i] - 0xFEE0);
            else if (chars[i] == '\u3000') chars[i] = ' ';
        }
        return new string(chars);
    }

    /// <summary>A model code rather than a sentence: one token with digits, a
    /// dash or a slash ("DHI-DSSPro8-Video-Base-License", "NT-RL"), or a short
    /// value of a few words that has digits ("MP RT 2K S", "Dell PowerEdge R260").</summary>
    internal static bool LooksLikeModelCode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var text = value.Trim();
        var tokens = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 1)
            return text.Length <= 40 && (text.Any(char.IsDigit) || text.IndexOfAny(['-', '/']) >= 0);
        return text.Any(char.IsDigit) && text.Length <= 26 && tokens.Length <= 5;
    }

    /// <summary>True when the value has a word or a length the narrow column
    /// cannot hold without breaking it mid-word.</summary>
    private static bool TooLongFor(string? value, int chars) =>
        !string.IsNullOrWhiteSpace(value)
        && (value.Trim().Length > chars * 2 || value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => w.Length > chars)
            || value.Trim().Split(' ').Length > 2);

    /// <summary>Whether the text already says the value, ignoring case, spaces
    /// and punctuation ("DSA& DIA" against "DSA & DIA").</summary>
    private static bool Mentions(string text, string value)
    {
        static string Squash(string x) => new(x.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        var v = Squash(value);
        return v.Length > 0 && Squash(text).Contains(v);
    }

    /// <summary>Brand box height when no line has a photo: the mark alone needs
    /// far less than a picture does.</summary>
    private const float BrandBoxHeight = 20;

    /// <summary>Box height shared by the Brand and Image cells. One constant
    /// because the two only line up while they agree, and they are set ten
    /// lines apart.</summary>
    private const float MediaBoxHeight = 30;

    private const string EmDash = "\u2014";

    /// <summary>
    /// How a unit is written on the document.
    ///
    /// The enum members stay as they are — they are the stored values, and
    /// renaming one would need a data migration — so only the printed form
    /// changes. Anything without an entry prints its own name, which is already
    /// the word a reader wants for Box, Set and Roll.
    /// </summary>
    private static readonly Dictionary<string, string> UnitNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Piece"] = "Pcs",
            ["Metre"] = "Mtr",
            ["Lot"] = "Lot",
        };

    internal static string Unit(string uom) =>
        UnitNames.TryGetValue(uom, out var name) ? name : uom;

    /// <summary>An em dash for an empty cell, so a blank reads as "not recorded"
    /// rather than as a column that failed to print.</summary>
    internal static string Dash(string? value) =>
        string.IsNullOrWhiteSpace(value) ? EmDash : value;

    private enum HAlign { Left, Center, Right }

    /// <summary>Each title sits exactly as the values under it do: left over
    /// left, centred over centred, right over right.</summary>
    private static void HeaderCell(IContainer container, string text, HAlign align)
    {
        var cell = container.Background(TitleBarBg).PaddingVertical(6).PaddingHorizontal(3).AlignMiddle();
        var styled = align switch { HAlign.Right => cell.AlignRight(), HAlign.Center => cell.AlignCenter(), _ => cell.AlignLeft() };
        styled.Text(text).FontSize(7.2f).Bold().FontColor(White);
    }

    private static IContainer Body(IContainer container, bool shaded) =>
        (shaded ? container.Background(RowAlt) : container)
            .BorderBottom(1).BorderColor(Line)
            .PaddingVertical(3).PaddingHorizontal(3)
            .AlignMiddle();

    /// <summary>Notes short enough to sit beside the total box without making
    /// the block taller than the box itself by much.</summary>
    private static bool ShortNotes(string notes) =>
        notes.Length <= 320 && notes.Split('\n').Length <= 6;

    private static void ComposeTotal(IContainer container, BoqPdfModel model, string? notesBeside)
    {
        // Nothing printed at all when none was given: a "Discount 0.00" line on
        // an ordinary quotation reads as an offer that was asked for and refused.
        var discounted = model.SpecialDiscount > 0;

        container.Column(column =>
        {
            column.Item().Row(row =>
            {
                // The total stays on the right, under the amounts it sums. The
                // notes use the space to its left, so they never spill onto a
                // page of their own.
                if (notesBeside is not null)
                    row.RelativeItem().PaddingRight(14).Element(x => ComposeNotes(x, notesBeside));
                else
                    row.RelativeItem();

                row.ConstantItem(260).Column(totals =>
                {
                    if (discounted)
                    {
                        // The figure the discount comes off, then what comes off
                        // it, then what is left — the order a reader checks them.
                        totals.Item().Element(x => TotalRow(
                            x, "Total", "الإجمالي", Money(model.Total)));

                        totals.Item().Element(x => TotalRow(
                            x, "Discount", "الخصم", Minus(model.SpecialDiscount), accent: true));
                    }

                    totals.Item().Element(x => TotalRow(
                        x,
                        discounted ? "FINAL AMOUNT (QAR)" : "TOTAL (QAR)",
                        discounted ? "المبلغ النهائي (ر.ق)" : "الإجمالي (ر.ق)",
                        Money(model.GrandTotal),
                        emphasis: true));
                });
            });

            // Full width rather than tucked under the box: the sentence runs
            // longer than the figure on any real job, and wrapping the amount
            // across two lines inside a 260pt column is how it stops being
            // readable as one number.
            //
            // It spells out what is payable, not what the lines came to — the
            // discount is part of the offer, not a note beside it. A figure can
            // be altered after the document leaves here with one keystroke; the
            // sentence has to be rewritten to agree with it.
            column.Item().PaddingTop(7).Row(words =>
            {
                words.ConstantItem(84).Text("AMOUNT IN WORDS")
                    .FontSize(7.5f).Bold().FontColor(Muted).LetterSpacing(0.06f);
                words.RelativeItem().Text(MoneyWords.English(model.GrandTotal))
                    .FontSize(8.5f).Italic().FontColor(Ink);
            });

            // The whole line is reversed, label included: the Arabic sentence
            // opens with "فقط" and closes with "لا غير", and set left to right it
            // would read with those two ends swapped.
            column.Item().PaddingTop(3).ContentFromRightToLeft().Row(words =>
            {
                words.ConstantItem(84).Text("المبلغ كتابةً")
                    .FontFamily(DocumentFonts.Arabic)
                    .FontSize(8f).Bold().FontColor(Muted);
                words.RelativeItem().Text(MoneyWords.Arabic(model.GrandTotal))
                    .FontFamily(DocumentFonts.Arabic)
                    .FontSize(9f).FontColor(Ink);
            });
        });
    }

    /// <summary>A subtracted amount, written the way a reader checks it: with the
    /// sign against the figure, not implied by the label.</summary>
    internal static string Minus(decimal value) => "−" + Money(value);

    /// <summary>
    /// One line of the totals block, labelled in both languages.
    ///
    /// The emphasised row is the amount payable and keeps the solid brand box the
    /// document has always ended on; the rows above it are plain, so the eye
    /// still lands on the figure that matters.
    /// </summary>
    private static void TotalRow(
        IContainer container,
        string label,
        string labelAr,
        string value,
        bool emphasis = false,
        bool accent = false)
    {
        var box = emphasis
            ? container.Background(TitleBarBg).Padding(9)
            : container.BorderBottom(1).BorderColor(Line).PaddingVertical(5).PaddingHorizontal(9);

        box.Row(row =>
        {
            row.RelativeItem().Column(text =>
            {
                text.Item().Text(label)
                    .FontSize(emphasis ? 10 : 9).Bold()
                    .FontColor(emphasis ? White : InkSoft);

                // Right-to-left on the cell, not the string: Arabic set in a
                // left-to-right flow puts its brackets on the wrong end of the
                // line. AlignLeft keeps the pair stacked against the same edge,
                // which reversing the direction would otherwise undo.
                text.Item().ContentFromRightToLeft().AlignLeft().Text(labelAr)
                    .FontFamily(DocumentFonts.Arabic)
                    .FontSize(emphasis ? 9 : 8)
                    .FontColor(emphasis ? White : Muted);
            });

            row.ConstantItem(110).AlignRight().AlignMiddle().Text(value)
                .FontSize(emphasis ? 13 : 9).Bold()
                .FontColor(emphasis ? White : accent ? Accent : Ink);
        });
    }

    private static void ComposeNotes(IContainer container, string body)
    {
        container.Border(1).BorderColor(PanelBorder).Padding(9).Column(column =>
        {
            column.Item().PaddingBottom(3).Text("NOTES")
                .FontSize(7.5f).Bold().FontColor(Brand).LetterSpacing(0.09f);
            column.Item().Text(body).FontColor(InkSoft);
        });
    }

    /// <summary>The logo, centred on every page, on the BACKGROUND layer — it sits
    /// under the content, not over it. That only works because the table rows no
    /// longer paint an opaque fill (see <see cref="Body"/>); the solid bands that
    /// remain — section headings, column headers, the total — hide it where they
    /// fall, which is what being behind something means. The layer does not
    /// displace content: the tables lay out exactly as they would without it.</summary>
    private static void ComposeWatermark(IContainer container)
    {
        if (WatermarkBytes.Length == 0) return;

        // Sized by width, not height: this lockup is portrait (roughly 1:1.56),
        // so 300pt across lands it about 470pt tall — centred on A4 with room
        // to spare at the head and foot.
        container.AlignCenter().AlignMiddle().Width(300).Image(WatermarkBytes).FitWidth();
    }

    /// <summary>Diagonal "DRAFT — NOT APPROVED" stamp for any document that
    /// has not cleared approval yet — including the approver's own preview
    /// copy, since that is the one file a builder can already download and it
    /// must never look like the finished quotation if it is forwarded by
    /// mistake. On the FOREGROUND layer, unlike <see cref="ComposeWatermark"/>:
    /// this has to sit over the tables, not under them, to stay legible.</summary>
    private static void ComposeDraftStamp(IContainer container)
    {
        container.AlignCenter().AlignMiddle().Rotate(-30).Text(text =>
        {
            text.AlignCenter();
            text.Line("DRAFT — NOT APPROVED").FontSize(40).Bold().FontColor(DraftRed);
            text.Line("مسودة — غير معتمدة").FontSize(22).Bold().FontColor(DraftRed);
        });
    }

    private static void ComposeFooter(IContainer container, BoqPdfModel model)
    {
        container.Column(column =>
        {
            column.Item().PaddingBottom(5).Height(1).Background(Line);
            column.Item().Row(row =>
            {
                row.RelativeItem().Text($"Jama Go Security Equipment · Doha, Qatar · {NumberWithRevision(model)}")
                    .FontSize(7.5f).FontColor(Muted);

                row.RelativeItem().AlignRight().Text(text =>
                {
                    text.DefaultTextStyle(x => x.FontSize(7.5f).FontColor(Muted));
                    text.Span("Page ");
                    text.CurrentPageNumber();
                    text.Span(" of ");
                    text.TotalPages();
                });
            });
        });
    }
}

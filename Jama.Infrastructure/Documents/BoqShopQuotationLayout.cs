using System.Globalization;
using System.Text.RegularExpressions;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Jama.Infrastructure.Documents;

/// <summary>
/// The Non-MOI quotation in the shop layout customers already know from EyeOnTask (JMQ004346): company name and
/// "Quotation" across the top, a Date / Valid for / Quote # box, Customer Details and Quote/Project Description
/// boxes, one priced table with a picture column, then the amount in words, totals, terms, the bank account,
/// "Authorised Signature" and the brand strip. No cover and no terms letter.
/// </summary>
internal static partial class BoqShopQuotationLayout
{
    private static readonly Color Band = Color.FromHex("#538DD5");
    private static readonly Color Title = Color.FromHex("#2190CF");
    private static readonly Color Ink = Color.FromHex("#111111");
    private static readonly Color Grid = Color.FromHex("#3A3A3A");
    private static readonly Color SectionBg = Color.FromHex("#EAF1FB");
    private static readonly Color White = Color.FromHex("#FFFFFF");

    private static readonly byte[] LogoBytes =
        Load("Jama.Infrastructure.Documents.Assets.jamago-quote-house-logo.png");
    private static readonly byte[] BrandStripBytes =
        Load("Jama.Infrastructure.Documents.Assets.quote-brand-strip.png");

    private const string Tagline = "Your security is our concern";
    private const string ValidFor = "30 days";

    private static readonly string[] DefaultTerms =
    [
        "1. All the above prices are in QAR (Qatari Riyals).",
        "2. Terms of Payment: 50% of Quote value as advance and remaining 50% after handing over the Project.",
        "3. Warranty: 1 Year Standard warranty against manufacturing defect (not applicable in case of force or misuse of power).",
    ];

    public static void Compose(IDocumentContainer container, BoqPdfModel model, Action<IContainer> draftStamp)
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.MarginVertical(24);
            page.MarginHorizontal(26);
            page.DefaultTextStyle(x => x.FontSize(8.5f).FontColor(Ink).FontFamily(DocumentFonts.BrandText));

            if (model.Watermark) page.Foreground().Element(draftStamp);
            page.Content().Column(column =>
            {
                column.Item().Element(x => ComposeTop(x, model));
                column.Item().PaddingTop(10).Element(x => ComposeParties(x, model));
                column.Item().PaddingTop(10).Element(x => ComposeItems(x, model));
                column.Item().Element(x => ComposeClosing(x, model));
            });
            page.Footer().Element(ComposeFooter);
        });
    }

    // ===== Top: company, "Quotation", logo and the quote box =====

    private static void ComposeTop(IContainer container, BoqPdfModel model)
    {
        container.Row(row =>
        {
            row.RelativeItem().Column(left =>
            {
                left.Item().Text(BoqPdfGenerator.CompanyName).FontSize(17).FontColor(Title);
                left.Item().Text(Tagline).FontSize(11).FontColor(Title);
                if (LogoBytes.Length > 0)
                    left.Item().PaddingTop(6).Width(128).Image(LogoBytes).FitWidth();
            });

            row.ConstantItem(210).Column(right =>
            {
                right.Item().AlignRight().Text("Quotation").FontSize(26).FontColor(Title);
                right.Item().PaddingTop(26).AlignRight().Width(170).Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn();
                        c.ConstantColumn(100);
                    });

                    void Line(string label, string value, bool bold = false)
                    {
                        table.Cell().AlignRight().PaddingRight(4).PaddingVertical(2).Text(label).FontSize(8.5f);
                        var cell = table.Cell().Border(0.6f).BorderColor(Grid).PaddingHorizontal(4).PaddingVertical(2)
                            .Text(value).FontSize(8.5f);
                        if (bold) cell.Bold();
                    }

                    Line("Date", model.IssueDate.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture));
                    Line("Valid for", ValidFor);
                    Line("Quote #", BoqPdfGenerator.NumberWithRevision(model), bold: true);
                    Line("Customer ID", "");
                });
            });
        });
    }

    // ===== Customer Details | Quote/Project Description =====

    private static void ComposeParties(IContainer container, BoqPdfModel model)
    {
        // The project name is printed only when it says something the customer's name does not — EyeOnTask
        // quotations came across with the customer's name typed in both.
        var project = string.Equals(model.ProjectName?.Trim(), model.ClientName?.Trim(), StringComparison.OrdinalIgnoreCase)
            ? ""
            : model.ProjectName?.Trim() ?? "";

        container.Row(row =>
        {
            row.RelativeItem().Border(0.6f).BorderColor(Grid).Column(box =>
            {
                box.Item().Element(BandCell).Text("Customer Details:").Bold().FontColor(White).FontSize(9);
                Field(box, "Name : ", model.ClientName);
                Field(box, "Location : ", model.SiteLocation);
                Field(box, "Mob : ", model.ContactNumber);
            });

            row.ConstantItem(22);

            row.RelativeItem().Border(0.6f).BorderColor(Grid).Column(box =>
            {
                box.Item().Element(BandCell).Text("Quote/Project Description").Bold().FontColor(White).FontSize(9);
                box.Item().MinHeight(54).Padding(4).Text(project).FontSize(8.5f);
            });
        });

        static void Field(ColumnDescriptor box, string label, string? value) =>
            box.Item().BorderTop(0.6f).BorderColor(Grid).PaddingHorizontal(4).PaddingVertical(3).Text(text =>
            {
                text.Span(label).Bold();
                text.Span(value?.Trim() ?? "");
            });
    }

    private static IContainer BandCell(IContainer container) =>
        container.Background(Band).PaddingHorizontal(5).PaddingVertical(3);

    // ===== The priced table =====

    private static void ComposeItems(IContainer container, BoqPdfModel model)
    {
        // Several sections print their title as a full-width row; a quotation with one section reads as the
        // single list EyeOnTask printed.
        var titled = model.Sections.Count(s => s.Lines.Count > 0) > 1;

        // One small table per row rather than one big table: a section title then travels with its first item
        // instead of being left alone at the foot of a page, and the column header still repeats on every page.
        container.Decoration(decoration =>
        {
            decoration.Before().Element(x => Grid7(x, table =>
            {
                foreach (var name in new[] { "S/N", "BRAND", "PICTURE", "DESCRIPTION", "QTY", "UNIT PRICE", "AMOUNT" })
                    table.Cell().Background(Band).Border(0.6f).BorderColor(Grid).PaddingVertical(3).AlignCenter()
                        .Text(name).FontColor(White).FontSize(8);
            }));

            decoration.Content().Column(column =>
            {
                var serial = 0;
                foreach (var section in model.Sections)
                {
                    if (section.Lines.Count == 0) continue;

                    var first = true;
                    foreach (var line in section.Lines)
                    {
                        var number = ++serial;
                        if (first && titled)
                            column.Item().ShowEntire().Column(block =>
                            {
                                block.Item().Background(SectionBg).Border(0.6f).BorderColor(Grid)
                                    .PaddingHorizontal(5).PaddingVertical(3).Text(section.Title).Bold().FontSize(8.5f);
                                block.Item().Element(x => Grid7(x, table => ComposeLine(table, number, line)));
                            });
                        else
                            column.Item().Element(x => Grid7(x, table => ComposeLine(table, number, line)));
                        first = false;
                    }
                }
            });
        });
    }

    private static void Grid7(IContainer container, Action<TableDescriptor> cells) =>
        container.Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.ConstantColumn(30);
                c.ConstantColumn(64);
                c.ConstantColumn(78);
                c.RelativeColumn();
                c.ConstantColumn(32);
                c.ConstantColumn(60);
                c.ConstantColumn(62);
            });
            cells(table);
        });

    private static void ComposeLine(TableDescriptor table, int serial, BoqPdfLine line)
    {
        IContainer Cell() => table.Cell().Border(0.6f).BorderColor(Grid).Padding(4);

        Cell().Text(serial.ToString(CultureInfo.InvariantCulture)).Bold();
        Cell().AlignCenter().Text(BoqPdfGenerator.Printable(line.Brand)?.Trim().ToUpperInvariant() ?? "")
            .Bold().AlignCenter();

        var picture = Cell().AlignCenter();
        if (line.Image is { Length: > 0 } image)
            picture.Height(58).Image(image).FitArea();
        else
            picture.Text("");

        Cell().Column(cell =>
        {
            var name = BoqPdfGenerator.Printable(line.ItemName)?.Trim() ?? "";
            cell.Item().Text(name).FontSize(8.5f);

            // Catalogue descriptions usually open with the item's own name; print only what follows it.
            var detail = BoqPdfGenerator.Printable(line.Description)?.Trim();
            if (detail is not null && name.Length > 0 && detail.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                detail = detail[name.Length..].TrimStart(',', '.', '-', ':', ';').Trim();
            if (!string.IsNullOrWhiteSpace(detail))
                cell.Item().PaddingTop(1).Text(detail).FontSize(7.5f);

            if (!string.IsNullOrWhiteSpace(line.DescriptionAr))
                cell.Item().PaddingTop(1).ContentFromRightToLeft().Text(line.DescriptionAr!.Trim())
                    .FontFamily(DocumentFonts.Arabic).FontSize(7.5f);
        });

        Cell().AlignCenter().Text(BoqPdfGenerator.Qty(line.Quantity));
        Cell().AlignCenter().Text(BoqPdfGenerator.Money(line.UnitRate));
        Cell().AlignCenter().Text(BoqPdfGenerator.Money(line.LineTotal));
    }

    // ===== Amount in words, totals, terms, bank, signature =====

    private static void ComposeClosing(IContainer container, BoqPdfModel model)
    {
        var terms = TermsOf(model.TermsOverride);
        var paymentNumber = terms
            .Select(t => NumberLead().Match(t))
            .Where(m => m.Success)
            .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
            .DefaultIfEmpty(terms.Count)
            .Max() + 1;

        container.Column(column =>
        {
            // Words, totals and the terms belong together: they move to the next page as one block rather than
            // leaving the totals stranded under the last row.
            column.Item().ShowEntire().PaddingTop(2).Row(row =>
            {
                row.RelativeItem().Column(left =>
                {
                    left.Item().Text(text =>
                    {
                        text.Span("AMOUNT IN WORDS:");
                        text.Span(MoneyWords.English(model.GrandTotal).ToUpperInvariant());
                    });
                    left.Item().PaddingTop(2).Width(270).Background(Band).PaddingHorizontal(5).PaddingVertical(1)
                        .Text("Term and conditions:").Bold().FontColor(White).FontSize(9.5f);
                    foreach (var term in terms)
                        left.Item().PaddingTop(2).Text(term).FontSize(8.5f);
                });

                row.ConstantItem(14);

                row.ConstantItem(160).PaddingTop(2).Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn();
                        c.ConstantColumn(78);
                    });

                    void Total(string label, string value, bool bold = false)
                    {
                        var name = table.Cell().AlignRight().PaddingRight(3).PaddingVertical(2).Text(label).FontSize(8.5f);
                        var figure = table.Cell().Border(0.6f).BorderColor(Grid).PaddingHorizontal(4).PaddingVertical(2)
                            .AlignCenter().Text(value).FontSize(bold ? 9 : 9.5f);
                        if (bold)
                        {
                            name.Bold();
                            figure.Bold();
                        }
                    }

                    Total("Subtotal (QR)", BoqPdfGenerator.Money(model.Total));
                    Total("Discount", model.SpecialDiscount > 0 ? BoqPdfGenerator.Money(model.SpecialDiscount) : "");
                    Total("Delivery charge", "");
                    Total("Grand Total", BoqPdfGenerator.Money(model.GrandTotal), bold: true);
                });
            });

            column.Item().ShowEntire().PaddingTop(12).Column(rest =>
            {
                rest.Item().Width(320).Border(0.6f).BorderColor(Grid).PaddingHorizontal(5).PaddingVertical(4).Column(bank =>
                {
                    bank.Item().Text($"{paymentNumber}. Payment details:-");
                    bank.Item().PaddingTop(2).Text("Account Holder: Jama Go");
                    bank.Item().PaddingTop(2).Text($"A/C: {CompanyPaymentDetails.AccountNumber}");
                    bank.Item().PaddingTop(2).PaddingLeft(28).Text("IBAN: QA11QIIB0000 0000 1113196013001");
                    bank.Item().PaddingTop(2).PaddingLeft(46).Text("Bank : Qatar International Islamic Bank, Salwa Road Branch");
                });

                rest.Item().PaddingTop(62).PaddingLeft(110).Width(230).Column(sign =>
                {
                    sign.Item().AlignCenter().Text("Authorised Signature").Bold();
                    sign.Item().PaddingTop(4).LineHorizontal(0.8f).LineColor(Ink);
                });
            });
        });
    }

    /// <summary>The quotation's own typed terms, or the three standard ones. Any payment-details lines typed into
    /// the terms are dropped: the account always prints from the payment box, so an old account copied in from
    /// EyeOnTask can never reach a customer.</summary>
    internal static List<string> TermsOf(string? typed)
    {
        if (string.IsNullOrWhiteSpace(typed)) return [.. DefaultTerms];

        var lines = new List<string>();
        foreach (var raw in typed.Replace("\r", "").Split('\n'))
        {
            if (raw.Contains("payment details", StringComparison.OrdinalIgnoreCase)) break;
            var line = raw.Trim();
            if (line.Length > 0) lines.Add(line);
        }

        return lines.Count > 0 ? lines : [.. DefaultTerms];
    }

    [GeneratedRegex(@"^\s*(\d+)\s*[.)]")]
    private static partial Regex NumberLead();

    // ===== Footer: brand strip and showroom =====

    private static void ComposeFooter(IContainer container)
    {
        container.Column(column =>
        {
            if (BrandStripBytes.Length > 0)
                column.Item().AlignCenter().Width(420).Image(BrandStripBytes).FitWidth();

            column.Item().PaddingTop(6).AlignCenter()
                .Text("Showroom Unit 41, Building 349, Street 340, Zone 56, Al Ain Complex, Salwa Road Doha-Qatar.")
                .FontSize(8);
            column.Item().AlignCenter()
                .Text($"Tel: +974 40013599, Mob: 31395879, E-mail: {BoqPdfGenerator.CompanyEmail}, Web: {BoqPdfGenerator.CompanyWebsite}")
                .FontSize(8);
            column.Item().PaddingTop(2).LineHorizontal(0.6f).LineColor(Grid);
            column.Item().PaddingTop(1).AlignCenter()
                .Text($"{BoqPdfGenerator.CompanyEmail} / {BoqPdfGenerator.CompanyWebsite}")
                .FontSize(8).FontColor(Title).Underline();
        });
    }

    private static byte[] Load(string name)
    {
        using var stream = typeof(BoqShopQuotationLayout).Assembly.GetManifestResourceStream(name);
        if (stream is null) return [];
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}

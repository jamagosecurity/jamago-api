using Jama.Application.Common.Interfaces;
using Jama.Infrastructure.Documents;
using UglyToad.PdfPig;

namespace Jama.Application.Tests;

/// <summary>The priced pages run as one compact list: many items per page, a section title never left alone at the
/// foot of a page, and quotes with photos, notes or an empty section still print.</summary>
public class BoqPdfCompactTests
{
    // A 1x1 PNG.
    private static readonly byte[] Photo = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private static BoqPdfModel Model(bool photos, int sections, int linesEach, string? notes = null)
    {
        var list = Enumerable.Range(1, sections).Select(s => new BoqPdfSection(
            $"{s}", $"Section {s}", 100m * linesEach,
            Enumerable.Range(1, linesEach).Select(i => new BoqPdfLine(
                $"{s}.{i}", $"Hikvision 4MP Bullet Camera {i}", "DS-2CD2043G2", "Hikvision", "Bullet", "Piece", 1, 100m, 100m)
            { Description = "4MP outdoor camera, 2.8mm lens, IR 40m", Image = photos && i % 2 == 0 ? Photo : null }).ToList()))
            .Append(new BoqPdfSection($"{sections + 1}", "Empty section", 0m, []))
            .ToList();
        var total = list.Sum(x => x.Subtotal);
        return new BoqPdfModel("JMG-TEST", "Project", "Doha", "Client", "+974 5555 0000", new DateOnly(2026, 12, 1), "Draft",
            notes, "Staff", total, 0m, total, list) { IncludeTermsPage = false };
    }

    private static int Pages(BoqPdfModel model)
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        using var pdf = PdfDocument.Open(new BoqPdfGenerator().Generate(model));
        return pdf.NumberOfPages;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Forty_items_fit_on_a_few_pages(bool photos)
    {
        // Cover + item pages: at least eight items to a page, notes and total included.
        var pages = Pages(Model(photos, 8, 5, notes: "Prices exclude installation."));
        Assert.InRange(pages, 2, 6);
    }

    [Fact]
    public void A_single_item_quote_with_notes_stays_on_one_item_page()
    {
        Assert.Equal(2, Pages(Model(false, 1, 1, notes: "Delivery within 3 days.")));
    }

    private const string LongSpec = "2MP IR Vari-focal Bullet WizMind Network Camera, 2MP 1/2.8\" CMOS, 1920 (H) × 1080 (V), 0.002 lux@F1.5 (Color, 30 IRE); 0.0002 lux@F1.5 (B/W, 30 IRE); 0 lux (Illuminator on), S/N Ratio \uFF1E 56 dB, Up to 60 m (197 ft) IR illumination, motorized vari-focal 2.7–13.5 mm lens, 120 dB WDR, IP67 and IK10.";

    public static BoqPdfModel CameraQuote()
    {
        var lines = Enumerable.Range(1, 9).Select(i => new BoqPdfLine(
            $"1.{i}", $"DH-IPC-HFW2241T-ZS - 2MP IR Vari-focal Bullet WizMind Network Camera", "DH-IPC-HFW2241T-ZS", "Dahua", "Bullet", "Piece", 5, 486m, 2430m)
        { Description = LongSpec, Image = Photo }).ToList();
        return new BoqPdfModel("JMG-TEST", "Project", "Doha", "Client", "+974 5555 0000", new DateOnly(2026, 12, 1), "Draft",
            null, "Staff", 21870m, 0m, 21870m, [new BoqPdfSection("1", "Main CCTV System", 21870m, lines)]) { IncludeTermsPage = false };
    }

    [Fact]
    public void Cameras_with_photos_and_long_specs_fit_several_to_a_page()
    {
        // Cover + items: nine cameras with full specs used to take three item pages.
        Assert.InRange(Pages(CameraQuote()), 2, 3);
    }

    [Fact]
    public void Full_width_signs_print_as_ordinary_ones()
    {
        Assert.Equal("S/N Ratio > 56 dB(x=1)", BoqPdfGenerator.Printable("S/N Ratio \uFF1E 56 dB\uFF08x\uFF1D1\uFF09"));
    }
}

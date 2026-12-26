using Jama.Application.Common.Interfaces;
using Jama.Infrastructure.Documents;
using UglyToad.PdfPig;

namespace Jama.Application.Tests.Boqs;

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

    public static BoqPdfModel ServiceQuote()
    {
        (string Type, string Model, string Desc)[] services =
        [
            ("Cable Pulling, Installation & Termination", "Cable Pulling", "Cable Pulling, Installation & Termination of Network ,Power and Fiber Cables"),
            ("Installation, Configuration & Camera Alignment", "Installation, Configuration & Camera Alignment", "Installation, Configuration & Camera Alignment"),
            ("Testing and Commissioning", "Testing and Commissioning", "Testing and Commissioning"),
            ("Supply and installation of GI/PVC Conduits and other Related", "Supply and installation of GI/PVC Conduits", "Supply and installation of GI/PVC Conduits and other Related Components"),
            ("Civil works", "Civil works", "Civil works, including interlock removal and reinstallation, ground excavation, and pole mounting installation"),
            ("Moi SSD License Approval ( DSA & DIA )", "Moi SSD License Approval ( DSA& DIA )", "Moi SSD License Approval (DSA & DIA)"),
        ];
        var lines = services.Select((x, i) => new BoqPdfLine($"11.{i + 1}", "Service", x.Model, "Jama Go", x.Type, "Lot", 1, 1000m, 1000m)
            { Description = x.Desc, Image = Photo }).ToList();
        return new BoqPdfModel("JMG-TEST", "Project", "Doha", "Client", "+974 5555 0000", new DateOnly(2026, 12, 1), "Draft",
            null, "Staff", 4000m, 100m, 3900m, [new BoqPdfSection("11", "Services", 6000m, lines)]) { IncludeTermsPage = false };
    }

    [Fact]
    public void Service_lines_with_long_types_stay_short()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        using var pdf = PdfDocument.Open(new BoqPdfGenerator().Generate(ServiceQuote()));
        Assert.Equal(2, pdf.NumberOfPages);
        // The words print whole, not broken across lines inside a narrow column.
        var words = pdf.GetPage(2).GetWords().Select(w => w.Text).ToList();
        Assert.Contains("Commissioning", words);
        Assert.DoesNotContain("Commissionin", words);
    }

    private const string LongNotes = """
        • HDD pricing and availability are valid for 7 days from the quotation date due to market price changes and stock availability.

        • Any additional work, modifications, or scope changes arising from instructions, comments, or requirements issued by MOI-SSD during design submission, approval, or inspection processes are excluded from this proposal and shall be subject to separate quotation and approval.

        • In case additional cameras are added, storage requirements and power (UPS) calculations will vary accordingly.

        • Our Price allows for only the items/scope that are mentioned in the Quote/ Proposal.
        """;

    public static BoqPdfModel LongNotesQuote(int cameras) => CameraQuote(cameras) with { Notes = LongNotes };

    public static BoqPdfModel CameraQuote(int cameras)
    {
        var model = CameraQuote();
        var lines = Enumerable.Range(0, cameras).Select(i => model.Sections[0].Lines[i % 9] with { Number = $"1.{i + 1}" }).ToList();
        return model with { Sections = [model.Sections[0] with { Lines = lines }] };
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(9)]
    public void Long_notes_print_whole_and_a_page_without_items_has_no_column_titles(int cameras)
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        using var pdf = PdfDocument.Open(new BoqPdfGenerator().Generate(LongNotesQuote(cameras)));
        var pages = Enumerable.Range(1, pdf.NumberOfPages).Select(n => string.Join(" ", pdf.GetPage(n).GetWords().Select(w => w.Text))).ToList();

        // Every note line lands on one page: the box is never cut in half.
        Assert.Single(pages, p => p.Contains("NOTES"));
        var notesPage = pages.Single(p => p.Contains("NOTES"));
        Assert.Contains("HDD", notesPage);
        Assert.Contains("Quote/ Proposal", notesPage);

        // Column titles only where items are.
        foreach (var page in pages.Skip(1).Where(p => !p.Contains("Bullet")))
            Assert.DoesNotContain("Unit Price", page);
    }
}

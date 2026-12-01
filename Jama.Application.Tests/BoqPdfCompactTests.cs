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
}

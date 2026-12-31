using Jama.Application.Boqs;
using Jama.Domain.Entities;
using Jama.Domain.Enums;
using Jama.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Tests.Boqs;

/// <summary>
/// Type, model and description can be changed on one quotation's line. The
/// change stays on that quotation: the stock item keeps its own values, an
/// untouched line follows the stock item, and a box cleared on purpose stays
/// blank instead of the stock item's text coming back.
/// </summary>
public class BoqLineOverrideTests
{
    private sealed record Request(IReadOnlyList<BoqSectionInput> Sections) : IBoqWrite
    {
        public string? ProjectName => "Test";
        public string? SiteLocation => null;
        public string? ClientName => null;
        public string? ContactNumber => null;
        public DateOnly? IssueDate => null;
        public BoqStatus Status => BoqStatus.Draft;
        public string? Notes => null;
        public string? TermsAndConditions => null;
        public string? TermsAndConditionsAr => null;
        public decimal SpecialDiscount => 0m;
    }

    private static async Task<(BoqLine Line, Camera Stock)> SaveAsync(BoqLineInput input)
    {
        var context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"boq-override-{Guid.NewGuid()}")
            .Options);
        var stock = new Camera
        {
            Id = Guid.CreateVersion7(),
            ItemName = "Service",
            Brand = "Jama Go",
            Type = "Fiber optic cable routing",
            ModelNo = "Fiber optic cable routing, retermination, fusion splicing",
            DescriptionEn = "Fiber termination and testing.",
            Category = ProductCategory.Cctv,
            Uom = UnitOfMeasurement.Lot,
            Rate = 100m,
        };
        context.Cameras.Add(stock);
        await context.SaveChangesAsync();

        var request = new Request([
            new BoqSectionInput
            {
                Title = BoqSectionTitles.MainCctv,
                Lines = [input with { CameraId = stock.Id, Quantity = 1 }],
            },
        ]);
        var (error, sections) = await BoqWriter.BuildAsync(
            new Boq { Id = Guid.CreateVersion7() }, request, context, TimeProvider.System, CancellationToken.None);

        Assert.Null(error);
        return (sections.Single().Lines.Single(), await context.Cameras.AsNoTracking().SingleAsync());
    }

    [Fact]
    public async Task An_untouched_line_prints_the_stock_items_type_and_model()
    {
        var (line, _) = await SaveAsync(new BoqLineInput());

        Assert.Null(line.TypeOverride);
        Assert.Null(line.ModelNoOverride);
        Assert.Null(line.DescriptionOverride);
        Assert.Equal("Fiber optic cable routing", line.PrintedType);
        Assert.Equal("Fiber optic cable routing, retermination, fusion splicing", line.PrintedModelNo);
    }

    [Fact]
    public async Task Changed_type_model_and_description_stay_on_this_quotation_only()
    {
        var (line, stock) = await SaveAsync(new BoqLineInput
        {
            TypeOverride = " Service ",
            ModelNoOverride = "FO-12",
            DescriptionOverride = "Fiber point to point.",
        });

        Assert.Equal("Service", line.PrintedType);
        Assert.Equal("FO-12", line.PrintedModelNo);
        Assert.Equal("Fiber point to point.", line.DescriptionOverride);
        // The stock item is never touched.
        Assert.Equal("Fiber optic cable routing", stock.Type);
        Assert.Equal("Fiber optic cable routing, retermination, fusion splicing", stock.ModelNo);
        Assert.Equal("Fiber termination and testing.", stock.DescriptionEn);
    }

    [Fact]
    public async Task A_cleared_box_stays_blank_instead_of_the_stock_text_coming_back()
    {
        var (line, stock) = await SaveAsync(new BoqLineInput
        {
            TypeOverride = "",
            ModelNoOverride = "   ",
            DescriptionOverride = "",
        });

        Assert.Equal(string.Empty, line.PrintedType);
        Assert.Equal(string.Empty, line.PrintedModelNo);
        Assert.Equal(string.Empty, line.DescriptionOverride);
        Assert.Equal("Fiber optic cable routing", stock.Type);
    }
}

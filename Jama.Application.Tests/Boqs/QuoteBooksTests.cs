using Jama.Application.Boqs;
using Jama.Application.Boqs.Commands.CreateBoq;
using Jama.Application.Boqs.Commands.UpdateBoq;
using Jama.Application.Boqs.Queries.GetBoqs;
using Jama.Application.Cameras.Queries.GetCameras;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Domain.Entities;
using Jama.Domain.Enums;
using Jama.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Tests.Boqs;

/// <summary>
/// MOI quotations and Non-MOI &amp; Villa quotations are two separate books, each with its own inventory.
/// These pin that the two never mix: numbering, lists, and which stock a quote may price from.
/// </summary>
public class QuoteBooksTests
{
    private sealed class Staff : ICurrentUser
    {
        public Guid UserId { get; } = Guid.NewGuid();
        public string DisplayName => "Sales";
        public string Role => Roles.Staff;
        public bool Has(string permission) => true;
        public bool IsSuperAdmin => false;
    }

    private static readonly DateTime Now = new(2026, 12, 3, 9, 0, 0, DateTimeKind.Utc);

    private static ApplicationDbContext NewContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"quote-books-{Guid.NewGuid()}")
            .Options);

    private static Camera Item(InventoryCatalogue catalogue, string model) => new()
    {
        Id = Guid.CreateVersion7(),
        Catalogue = catalogue,
        ItemName = model,
        Brand = "Hikvision",
        Type = "Bullet",
        ModelNo = model,
        Rate = 500m,
        Uom = UnitOfMeasurement.Piece,
        CreatedAt = Now,
    };

    private static CreateBoqCommand Quote(BoqKind kind, Guid itemId) => new()
    {
        Kind = kind,
        ProjectName = $"{kind} job",
        Sections = [new BoqSectionInput { Title = "CCTV", Lines = [new BoqLineInput { CameraId = itemId, Quantity = 2 }] }],
    };

    private static async Task<BoqDto> CreateAsync(ApplicationDbContext context, ICurrentUser actor, CreateBoqCommand command)
    {
        var result = await new CreateBoqCommandHandler(context, actor, TimeProvider.System).Handle(command, CancellationToken.None);
        Assert.True(result.Succeeded, string.Join(" ", result.Errors));
        return result.Data!;
    }

    [Fact]
    public async Task Projects_quotes_number_on_their_own_sequence()
    {
        await using var context = NewContext();
        var actor = new Staff();
        var moiItem = Item(InventoryCatalogue.Moi, "M-1");
        var projectItem = Item(InventoryCatalogue.Projects, "P-1");
        context.Cameras.AddRange(moiItem, projectItem);
        await context.SaveChangesAsync();

        var moi = await CreateAsync(context, actor, Quote(BoqKind.Moi, moiItem.Id));
        var nonMoi = await CreateAsync(context, actor, Quote(BoqKind.NonMoi, projectItem.Id));
        var villa = await CreateAsync(context, actor, Quote(BoqKind.Villa, projectItem.Id));

        Assert.Equal("JMG-00001", moi.BoqNumber);
        Assert.Equal("JMP-00001", nonMoi.BoqNumber);
        Assert.Equal("JMP-00002", villa.BoqNumber);
        Assert.Equal(BoqKind.Villa, villa.Kind);
    }

    [Fact]
    public async Task A_quote_cannot_price_from_the_other_books_inventory()
    {
        await using var context = NewContext();
        var actor = new Staff();
        var moiItem = Item(InventoryCatalogue.Moi, "M-1");
        var projectItem = Item(InventoryCatalogue.Projects, "P-1");
        context.Cameras.AddRange(moiItem, projectItem);
        await context.SaveChangesAsync();

        var handler = new CreateBoqCommandHandler(context, actor, TimeProvider.System);

        Assert.False((await handler.Handle(Quote(BoqKind.Villa, moiItem.Id), CancellationToken.None)).Succeeded);
        Assert.False((await handler.Handle(Quote(BoqKind.Moi, projectItem.Id), CancellationToken.None)).Succeeded);
    }

    [Fact]
    public async Task Each_list_shows_only_its_own_book()
    {
        await using var context = NewContext();
        var actor = new Staff();
        var moiItem = Item(InventoryCatalogue.Moi, "M-1");
        var projectItem = Item(InventoryCatalogue.Projects, "P-1");
        context.Cameras.AddRange(moiItem, projectItem);
        await context.SaveChangesAsync();

        await CreateAsync(context, actor, Quote(BoqKind.Moi, moiItem.Id));
        await CreateAsync(context, actor, Quote(BoqKind.NonMoi, projectItem.Id));
        await CreateAsync(context, actor, Quote(BoqKind.Villa, projectItem.Id));

        var list = new GetBoqsQueryHandler(context, actor);
        var moiBook = (await list.Handle(new GetBoqsQuery(), CancellationToken.None)).Data!;
        var projects = (await list.Handle(new GetBoqsQuery { Projects = true }, CancellationToken.None)).Data!;
        var villas = (await list.Handle(new GetBoqsQuery { Projects = true, Kind = BoqKind.Villa }, CancellationToken.None)).Data!;

        Assert.Equal(1, moiBook.TotalCount);
        Assert.Equal(2, projects.TotalCount);
        Assert.Single(villas.Items);
        Assert.Equal(BoqKind.Villa, villas.Items[0].Kind);

        var items = new GetCamerasQueryHandler(context, actor);
        var moiStock = (await items.Handle(new GetCamerasQuery(), CancellationToken.None)).Data!;
        var projectStock = (await items.Handle(new GetCamerasQuery { Catalogue = InventoryCatalogue.Projects }, CancellationToken.None)).Data!;
        Assert.Equal("M-1", Assert.Single(moiStock.Items).ModelNo);
        Assert.Equal("P-1", Assert.Single(projectStock.Items).ModelNo);
    }

    [Fact]
    public async Task A_projects_quote_can_switch_between_NonMoi_and_Villa_but_never_become_MOI()
    {
        await using var context = NewContext();
        var actor = new Staff();
        var projectItem = Item(InventoryCatalogue.Projects, "P-1");
        context.Cameras.Add(projectItem);
        await context.SaveChangesAsync();

        var created = await CreateAsync(context, actor, Quote(BoqKind.NonMoi, projectItem.Id));
        var update = new UpdateBoqCommandHandler(context, actor, TimeProvider.System);
        UpdateBoqCommand Edit(BoqKind kind) => new()
        {
            Id = created.Id,
            Kind = kind,
            ProjectName = created.ProjectName,
            Sections = [new BoqSectionInput { Title = "CCTV", Lines = [new BoqLineInput { CameraId = projectItem.Id, Quantity = 2 }] }],
        };

        var villa = await update.Handle(Edit(BoqKind.Villa), CancellationToken.None);
        Assert.True(villa.Succeeded, string.Join(" ", villa.Errors));
        Assert.Equal(BoqKind.Villa, villa.Data!.Kind);

        var moi = await update.Handle(Edit(BoqKind.Moi), CancellationToken.None);
        Assert.True(moi.Succeeded, string.Join(" ", moi.Errors));
        Assert.Equal(BoqKind.Villa, moi.Data!.Kind);
    }
}

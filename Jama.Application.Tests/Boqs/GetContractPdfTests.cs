using Jama.Application.Boqs.Queries.GetContractPdf;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Domain.Entities;
using Jama.Domain.Enums;
using Jama.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Tests.Boqs;

/// <summary>
/// A contract represents an agreement, so — unlike the plain quotation PDF,
/// which prints a watermarked draft at any status — it does not exist at all
/// until the quotation is Approved. Pins that refusal, and that an approved
/// one succeeds and carries the quotation's own figures.
/// </summary>
public class GetContractPdfTests
{
    private sealed class FakeCurrentUser(Guid userId, bool canApprove = false, bool canManage = true) : ICurrentUser
    {
        public Guid UserId { get; } = userId;
        public string DisplayName => "Test User";
        public string Role => Roles.Staff;
        public bool Has(string permission) =>
            (canApprove && permission == Permissions.BoqApprove) || (canManage && permission == Permissions.BoqManage);
        public bool IsSuperAdmin => false;
    }

    private sealed class FakeContractPdfGenerator : IContractPdfGenerator
    {
        public ContractPdfModel? Last { get; private set; }

        public byte[] Generate(ContractPdfModel model)
        {
            Last = model;
            return [1, 2, 3];
        }
    }

    private sealed class FakeContractTextTemplate : IContractTextTemplate
    {
        public string BuildDefault(ContractTextModel model) => "default contract text";
    }

    private static ApplicationDbContext NewContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"contract-pdf-{Guid.NewGuid()}")
            .Options);

    private static async Task<(ApplicationDbContext Context, Boq Boq)> SeedAsync(BoqStatus status)
    {
        var context = NewContext();
        var now = new DateTime(2026, 9, 19, 9, 0, 0, DateTimeKind.Utc);

        var boq = new Boq
        {
            Id = Guid.CreateVersion7(),
            BoqNumber = "JMG-00037",
            ProjectName = "Villa 22",
            ClientName = "Ahmed Al-Kuwari",
            ContactNumber = "+974 5555 1234",
            SiteLocation = "Doha, Qatar",
            Status = status,
            Total = 2_246_097m,
            GrandTotal = 2_246_097m,
            CreatedAt = now,
            ApprovedAt = status == BoqStatus.Approved ? now : null,
        };

        context.Boqs.Add(boq);
        await context.SaveChangesAsync();

        return (context, boq);
    }

    [Theory]
    [InlineData(BoqStatus.Draft)]
    [InlineData(BoqStatus.Submitted)]
    [InlineData(BoqStatus.Rejected)]
    public async Task A_contract_cannot_be_generated_before_the_quotation_is_approved(BoqStatus status)
    {
        var (context, boq) = await SeedAsync(status);
        var actor = new FakeCurrentUser(boq.PreparedById);

        var result = await new GetContractPdfQueryHandler(
            context, new FakeContractPdfGenerator(), new FakeContractTextTemplate(), actor).Handle(
            new GetContractPdfQuery(boq.Id), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains(
            "A contract can only be generated once this quotation is approved.", result.Errors);
    }

    [Fact]
    public async Task An_approved_quotation_produces_a_contract()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Approved);
        var actor = new FakeCurrentUser(boq.PreparedById);

        var result = await new GetContractPdfQueryHandler(
            context, new FakeContractPdfGenerator(), new FakeContractTextTemplate(), actor).Handle(
            new GetContractPdfQuery(boq.Id), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("JMG-00037 Rev0 Contract.pdf", result.Data!.FileName);
        Assert.NotEmpty(result.Data.Content);
    }

    [Fact]
    public async Task Someone_who_cannot_see_the_quotation_cannot_generate_its_contract()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Approved);
        boq.Status = BoqStatus.Submitted; // not yet visible to a stranger, and not approved either
        await context.SaveChangesAsync();

        var stranger = new FakeCurrentUser(Guid.CreateVersion7());

        var result = await new GetContractPdfQueryHandler(
            context, new FakeContractPdfGenerator(), new FakeContractTextTemplate(), stranger).Handle(
            new GetContractPdfQuery(boq.Id), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("BOQ not found.", result.Errors);
    }

    [Fact]
    public async Task The_contract_carries_the_project_name_and_no_BOQ_page()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Approved);
        boq.Sections.Add(new BoqSection
        {
            Id = Guid.CreateVersion7(), BoqId = boq.Id, Title = "Main CCTV System", SortOrder = 1,
            Lines = [new BoqLine { Id = Guid.CreateVersion7(), ItemName = "NVR 32-Channel", Quantity = 2, UnitRate = 3_900m, LineTotal = 7_800m, SortOrder = 1 }],
        });
        await context.SaveChangesAsync();
        var generator = new FakeContractPdfGenerator();

        var result = await new GetContractPdfQueryHandler(
            context, generator, new FakeContractTextTemplate(), new FakeCurrentUser(boq.PreparedById)).Handle(
            new GetContractPdfQuery(boq.Id), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("Villa 22", generator.Last!.ProjectName);
        // The contract model has nothing to carry a bill of quantities in any more.
        Assert.DoesNotContain(typeof(ContractPdfModel).GetProperties(), p => p.Name == "Prices");
    }

    [Fact]
    public async Task Any_office_account_can_open_a_created_contract()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Approved);
        boq.ContractCreatedAt = DateTime.UtcNow;
        boq.ContractCreatedByName = "Office";
        await context.SaveChangesAsync();
        var plainStaff = new FakeCurrentUser(Guid.CreateVersion7(), canApprove: false, canManage: false);

        var result = await new GetContractPdfQueryHandler(
            context, new FakeContractPdfGenerator(), new FakeContractTextTemplate(), plainStaff).Handle(
            new GetContractPdfQuery(boq.Id), CancellationToken.None);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task A_contract_not_created_yet_is_held_back_from_accounts_that_cannot_make_contracts()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Approved);
        var plainStaff = new FakeCurrentUser(Guid.CreateVersion7(), canApprove: false, canManage: false);

        var result = await new GetContractPdfQueryHandler(
            context, new FakeContractPdfGenerator(), new FakeContractTextTemplate(), plainStaff).Handle(
            new GetContractPdfQuery(boq.Id), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("This contract has not been created yet.", result.Errors);
    }
}

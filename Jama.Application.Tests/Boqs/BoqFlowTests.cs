using Jama.Application.Boqs.Queries.GetBoqFlow;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Domain.Entities;
using Jama.Domain.Enums;
using Jama.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Tests.Boqs;

/// <summary>
/// The document chain across the top of a quotation: the quotation, its proforma invoice and its contract, and
/// whether this account may create the contract from the "+" menu.
/// </summary>
public class BoqFlowTests
{
    private sealed class Actor(bool manage = false, bool approve = false, bool proforma = false, Guid? id = null) : ICurrentUser
    {
        public Guid UserId { get; } = id ?? Guid.CreateVersion7();
        public string DisplayName => "Tester";
        public string Role => Roles.Staff;
        public bool Has(string p) =>
            (manage && p == Permissions.BoqManage) || (approve && p == Permissions.BoqApprove) || (proforma && p == Permissions.ProformaManage);
        public bool IsSuperAdmin => false;
    }

    private static ApplicationDbContext NewContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase($"boq-flow-{Guid.NewGuid()}").Options);

    private static Boq Quotation(BoqStatus status) => new()
    {
        Id = Guid.CreateVersion7(),
        BoqNumber = "JMG-00200",
        ProjectName = "Villa",
        Status = status,
        CreatedAt = new DateTime(2026, 11, 28, 8, 48, 0, DateTimeKind.Utc),
        ApprovedAt = status == BoqStatus.Approved ? new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc) : null,
    };

    [Fact]
    public async Task An_approved_quotation_without_a_contract_offers_create_a_contract_to_people_who_make_contracts()
    {
        await using var context = NewContext();
        var boq = Quotation(BoqStatus.Approved);
        context.Boqs.Add(boq);
        await context.SaveChangesAsync();

        var flow = (await new GetBoqFlowQueryHandler(context, new Actor(manage: true))
            .Handle(new GetBoqFlowQuery(boq.Id), CancellationToken.None)).Data!;

        Assert.True(flow.CanCreateContract);
        Assert.Null(flow.Contract);
        Assert.Null(flow.Proforma);
        Assert.False(flow.CanOpenProforma);
        Assert.Equal(BoqStatus.Approved, flow.Status);
    }

    [Fact]
    public async Task The_chain_shows_the_proforma_and_the_contract_once_they_exist()
    {
        await using var context = NewContext();
        var boq = Quotation(BoqStatus.Approved);
        boq.ContractCreatedAt = new DateTime(2026, 11, 29, 9, 0, 0, DateTimeKind.Utc);
        boq.ContractCreatedByName = "Sara";
        context.Boqs.Add(boq);
        context.ProformaInvoices.Add(new ProformaInvoice
        {
            Number = "PI-JG-00007", BoqId = boq.Id, IssuedOn = new DateOnly(2026, 11, 29), IssuedById = Guid.CreateVersion7(), IssuedByName = "Office",
        });
        await context.SaveChangesAsync();

        var flow = (await new GetBoqFlowQueryHandler(context, new Actor(manage: true, proforma: true))
            .Handle(new GetBoqFlowQuery(boq.Id), CancellationToken.None)).Data!;

        Assert.Equal("PI-JG-00007", flow.Proforma!.Number);
        Assert.Equal("Sara", flow.Contract!.CreatedByName);
        Assert.False(flow.CanCreateContract);
        Assert.True(flow.CanOpenProforma);
    }

    [Theory]
    [InlineData(BoqStatus.Draft)]
    [InlineData(BoqStatus.Submitted)]
    [InlineData(BoqStatus.Rejected)]
    public async Task Create_a_contract_waits_for_approval(BoqStatus status)
    {
        await using var context = NewContext();
        var maker = new Actor(manage: true);
        var boq = Quotation(status);
        boq.PreparedById = maker.UserId;
        context.Boqs.Add(boq);
        await context.SaveChangesAsync();

        var flow = (await new GetBoqFlowQueryHandler(context, maker)
            .Handle(new GetBoqFlowQuery(boq.Id), CancellationToken.None)).Data!;

        Assert.False(flow.CanCreateContract);
    }

    [Fact]
    public async Task Someone_who_cannot_see_the_quotation_gets_no_chain()
    {
        await using var context = NewContext();
        var boq = Quotation(BoqStatus.Submitted);
        context.Boqs.Add(boq);
        await context.SaveChangesAsync();

        var result = await new GetBoqFlowQueryHandler(context, new Actor(manage: true))
            .Handle(new GetBoqFlowQuery(boq.Id), CancellationToken.None);

        Assert.False(result.Succeeded);
    }
}

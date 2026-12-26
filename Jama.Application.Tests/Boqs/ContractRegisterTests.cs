using Jama.Application.Boqs.Commands.CreateBoqContract;
using Jama.Application.Boqs.Commands.UpdateBoqContractText;
using Jama.Application.Boqs.Queries.GetContractPdf;
using Jama.Application.Boqs.Queries.GetContracts;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Domain.Entities;
using Jama.Domain.Enums;
using Jama.Infrastructure.Data;
using Jama.Infrastructure.Documents;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Tests.Boqs;

/// <summary>
/// The contract register: "Create contract" makes the contract and records who made it, every later save records
/// who changed it, and every office account can see the list — done and not-done contracts, who created each and
/// who changed it. The contract itself no longer carries the BOQ.
/// </summary>
public class ContractRegisterTests
{
    private sealed class Actor(string name, bool canManage) : ICurrentUser
    {
        public Guid UserId { get; } = Guid.CreateVersion7();
        public string DisplayName => name;
        public string Role => Roles.Staff;
        public bool Has(string permission) => canManage && permission == Permissions.BoqManage;
        public bool IsSuperAdmin => false;
    }

    private sealed class FixedText : IContractTextTemplate
    {
        public string BuildDefault(ContractTextModel model) => $"default contract for {model.ContractNumber}";
    }

    private static ApplicationDbContext NewContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"contract-register-{Guid.NewGuid()}")
            .Options);

    private static Boq Quotation(string number, BoqStatus status) => new()
    {
        Id = Guid.CreateVersion7(),
        BoqNumber = number,
        ProjectName = $"Villa {number}",
        ClientName = "Ahmed Al-Kuwari",
        SiteLocation = "Doha",
        Status = status,
        GrandTotal = 10_000m,
        CreatedAt = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc),
        ApprovedAt = status == BoqStatus.Approved ? new DateTime(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc) : null,
    };

    [Fact]
    public async Task Create_contract_records_who_created_it_and_fixes_the_wording()
    {
        await using var context = NewContext();
        var boq = Quotation("JMG-00101", BoqStatus.Approved);
        context.Boqs.Add(boq);
        await context.SaveChangesAsync();
        var sara = new Actor("Sara", canManage: true);

        var result = await new CreateBoqContractCommandHandler(context, new FixedText(), sara)
            .Handle(new CreateBoqContractCommand(boq.Id), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.NotNull(boq.ContractCreatedAt);
        Assert.Equal("Sara", boq.ContractCreatedByName);
        Assert.Equal(sara.UserId, boq.ContractCreatedById);
        Assert.Equal("default contract for JMG-00101", boq.ContractText);
        var change = Assert.Single(context.ContractChanges);
        Assert.Equal(ContractChangeAction.Created, change.Action);
        Assert.Equal("Sara", change.ByName);
        Assert.Equal("JMG-00101", change.BoqNumber);
    }

    [Fact]
    public async Task A_contract_cannot_be_created_twice_or_before_approval()
    {
        await using var context = NewContext();
        var manager = new Actor("Sara", canManage: true);
        var approved = Quotation("JMG-00102", BoqStatus.Approved);
        var submitted = Quotation("JMG-00103", BoqStatus.Submitted);
        submitted.PreparedById = manager.UserId; // her own quotation, so she can see it while it waits
        context.Boqs.AddRange(approved, submitted);
        await context.SaveChangesAsync();
        var handler = new CreateBoqContractCommandHandler(context, new FixedText(), manager);

        Assert.True((await handler.Handle(new CreateBoqContractCommand(approved.Id), CancellationToken.None)).Succeeded);
        var again = await handler.Handle(new CreateBoqContractCommand(approved.Id), CancellationToken.None);
        var early = await handler.Handle(new CreateBoqContractCommand(submitted.Id), CancellationToken.None);

        Assert.Contains("This contract has already been created.", again.Errors);
        Assert.Contains("A contract can only be created once this quotation is approved.", early.Errors);
        Assert.Single(context.ContractChanges);
    }

    [Fact]
    public async Task Saving_the_contract_screen_creates_it_first_then_every_save_is_a_change_with_who_made_it()
    {
        await using var context = NewContext();
        var boq = Quotation("JMG-00104", BoqStatus.Approved);
        context.Boqs.Add(boq);
        await context.SaveChangesAsync();

        await new UpdateBoqContractTextCommandHandler(context, new Actor("Sara", true))
            .Handle(new UpdateBoqContractTextCommand(boq.Id, "first wording"), CancellationToken.None);
        await new UpdateBoqContractTextCommandHandler(context, new Actor("Omar", true))
            .Handle(new UpdateBoqContractTextCommand(boq.Id, "second wording"), CancellationToken.None);

        Assert.Equal("Sara", boq.ContractCreatedByName);
        Assert.Equal("Omar", boq.ContractUpdatedByName);
        Assert.NotNull(boq.ContractUpdatedAt);
        Assert.Equal("second wording", boq.ContractText);
        Assert.Equal(
            [ContractChangeAction.Created, ContractChangeAction.Updated],
            context.ContractChanges.OrderBy(c => c.CreatedAt).Select(c => c.Action).ToList());
    }

    [Fact]
    public async Task The_register_lists_only_created_contracts_for_any_office_account()
    {
        await using var context = NewContext();
        var done = Quotation("JMG-00105", BoqStatus.Approved);
        done.ContractCreatedAt = new DateTime(2026, 11, 3, 9, 0, 0, DateTimeKind.Utc);
        done.ContractCreatedByName = "Sara";
        done.ContractUpdatedAt = new DateTime(2026, 11, 4, 9, 0, 0, DateTimeKind.Utc);
        done.ContractUpdatedByName = "Omar";
        var notDone = Quotation("JMG-00106", BoqStatus.Approved);
        var draft = Quotation("JMG-00107", BoqStatus.Draft);
        context.Boqs.AddRange(done, notDone, draft);
        context.ContractChanges.Add(new ContractChange { BoqId = done.Id, BoqNumber = done.BoqNumber, Action = ContractChangeAction.Created, ByName = "Sara" });
        await context.SaveChangesAsync();
        var plainStaff = new Actor("Accountant", canManage: false);

        var result = await new GetContractsQueryHandler(context, plainStaff)
            .Handle(new GetContractsQuery(), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.False(result.Data!.CanManage);
        // Only the contract that was created — an approved quotation without one, and a draft, are not listed.
        var doneRow = Assert.Single(result.Data.Items);
        Assert.Equal("JMG-00105", doneRow.BoqNumber);
        Assert.True(doneRow.IsCreated);
        Assert.Equal("Sara", doneRow.CreatedByName);
        Assert.Equal("Omar", doneRow.UpdatedByName);
        Assert.Equal(1, doneRow.ChangeCount);
    }

    [Fact]
    public async Task A_contracts_history_shows_every_step_newest_first()
    {
        await using var context = NewContext();
        var boq = Quotation("JMG-00108", BoqStatus.Approved);
        context.Boqs.Add(boq);
        await context.SaveChangesAsync();
        await new CreateBoqContractCommandHandler(context, new FixedText(), new Actor("Sara", true))
            .Handle(new CreateBoqContractCommand(boq.Id), CancellationToken.None);
        await Task.Delay(5);
        await new UpdateBoqContractTextCommandHandler(context, new Actor("Omar", true))
            .Handle(new UpdateBoqContractTextCommand(boq.Id, "changed"), CancellationToken.None);

        var result = await new GetContractsQueryHandler(context, new Actor("Accountant", false))
            .Handle(new GetContractQuery(boq.Id), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(["Omar", "Sara"], result.Data!.History.Select(h => h.ByName).ToList());
        Assert.Equal(ContractChangeAction.Updated, result.Data.History[0].Action);
        Assert.Equal("Sara", result.Data.Contract.CreatedByName);
    }

    [Fact]
    public void The_default_contract_wording_no_longer_mentions_the_BOQ()
    {
        var text = new ContractTextTemplate().BuildDefault(new ContractTextModel(
            "JMG-00109", 0, new DateTime(2026, 11, 2), "Villa", "Doha", "Ahmed", 10_000m));

        Assert.DoesNotContain("BOQ", text);
        Assert.DoesNotContain("جدول الكميات", text);
        Assert.Contains("JMG-00109", text);
    }

    private sealed class CapturePdf : IContractPdfGenerator
    {
        public ContractPdfModel? Last { get; private set; }
        public byte[] Generate(ContractPdfModel model) { Last = model; return [1]; }
    }

    [Fact]
    public async Task Preview_prints_the_wording_on_screen_and_saves_nothing()
    {
        await using var context = NewContext();
        var boq = Quotation("JMG-00110", BoqStatus.Approved);
        boq.ContractText = "saved wording";
        boq.ContractCreatedAt = DateTime.UtcNow;
        context.Boqs.Add(boq);
        await context.SaveChangesAsync();
        var pdf = new CapturePdf();

        var result = await new GetContractPdfQueryHandler(context, pdf, new FixedText(), new Actor("Sara", true))
            .Handle(new GetContractPdfQuery(boq.Id, "wording still being typed"), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("wording still being typed", pdf.Last!.Body);
        Assert.Equal("saved wording", boq.ContractText);
        Assert.Empty(context.ContractChanges);
    }

    [Fact]
    public async Task Only_people_who_make_contracts_can_preview_unsaved_wording()
    {
        await using var context = NewContext();
        var boq = Quotation("JMG-00111", BoqStatus.Approved);
        boq.ContractCreatedAt = DateTime.UtcNow;
        context.Boqs.Add(boq);
        await context.SaveChangesAsync();

        var result = await new GetContractPdfQueryHandler(context, new CapturePdf(), new FixedText(), new Actor("Accountant", false))
            .Handle(new GetContractPdfQuery(boq.Id, "anything"), CancellationToken.None);

        Assert.False(result.Succeeded);
    }
}

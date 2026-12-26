using Jama.Application.Boqs.Commands.CreateBoq;
using Jama.Application.Boqs.Commands.ApproveBoq;
using Jama.Application.Boqs.Commands.RejectBoq;
using Jama.Application.Boqs.Commands.SubmitBoq;
using Jama.Application.Boqs.Commands.UpdateBoq;
using Jama.Application.Boqs;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Domain.Entities;
using Jama.Domain.Enums;
using Jama.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Tests.Boqs;

/// <summary>
/// Building a quotation and deciding on one are different jobs held by different
/// people. These pin the part of that split which lives in the domain: where a
/// document may go from where it is, what each step records, and what the trail
/// is not allowed to forget.
///
/// Who may call which endpoint is authorization and is pinned by the policies in
/// Jama.Web — not repeated here, so the two cannot drift into disagreeing.
/// </summary>
public class BoqApprovalWorkflowTests
{
    private sealed class FakeCurrentUser(string name) : ICurrentUser
    {
        public Guid UserId { get; } = Guid.NewGuid();
        public string DisplayName => name;
        public string Role => Roles.Staff;

        /// <summary>Mostly not what these tests are about — the endpoint policies
        /// decide who may call what, and they are pinned in Jama.Web. Settable per
        /// test for the one rule that does live in the handler: BoqAmend.</summary>
        public HashSet<string> Granted { get; init; } = [];

        public bool Has(string permission) => Granted.Contains(permission);

        /// <summary>Set per test — the amendment rule turns on it.</summary>
        public bool IsSuperAdmin { get; init; }
    }

    private static readonly DateTime Now = new(2026, 9, 6, 9, 0, 0, DateTimeKind.Utc);

    private static ApplicationDbContext NewContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"boq-approval-{Guid.NewGuid()}")
            .Options);

    /// <summary>A quotation with one priced line, in the state given.</summary>
    private static async Task<(ApplicationDbContext Context, Boq Boq)> SeedAsync(
        BoqStatus status = BoqStatus.Draft)
    {
        var context = NewContext();

        var boq = new Boq
        {
            Id = Guid.CreateVersion7(),
            BoqNumber = "JMG-00001",
            ProjectName = "Villa 22",
            Status = status,
            Total = 1650m,
            GrandTotal = 1650m,
            CreatedAt = Now,
        };
        var section = new BoqSection
        {
            Id = Guid.CreateVersion7(),
            BoqId = boq.Id,
            Title = BoqSectionTitles.MainCctv,
            SortOrder = 0,
            CreatedAt = Now,
        };
        section.Lines.Add(new BoqLine
        {
            Id = Guid.CreateVersion7(),
            BoqSectionId = section.Id,
            ItemName = "DS-2CD2143G2-I",
            Uom = UnitOfMeasurement.Piece,
            Quantity = 1,
            UnitRate = 1650m,
            CatalogueRate = 1650m,
            SortOrder = 0,
            CreatedAt = Now,
        });
        boq.Sections.Add(section);

        context.Boqs.Add(boq);
        await context.SaveChangesAsync();

        return (context, boq);
    }

    private static TimeProvider Clock => TimeProvider.System;

    private static Task<Jama.Application.Common.Models.ApiResult<BoqDto>> SubmitAsync(
        ApplicationDbContext context, Guid id, ICurrentUser actor) =>
        new SubmitBoqCommandHandler(context, actor, Clock)
            .Handle(new SubmitBoqCommand(id), CancellationToken.None);

    private static Task<Jama.Application.Common.Models.ApiResult<BoqDto>> ApproveAsync(
        ApplicationDbContext context, Guid id, ICurrentUser actor) =>
        new ApproveBoqCommandHandler(context, actor, Clock)
            .Handle(new ApproveBoqCommand { Id = id }, CancellationToken.None);

    private static Task<Jama.Application.Common.Models.ApiResult<BoqDto>> RejectAsync(
        ApplicationDbContext context, Guid id, ICurrentUser actor, string reason) =>
        new RejectBoqCommandHandler(context, actor, Clock)
            .Handle(new RejectBoqCommand { Id = id, Reason = reason }, CancellationToken.None);

    // ===== Permissions =====

    [Fact]
    public void Building_a_quotation_does_not_carry_the_right_to_approve_one()
    {
        // The whole point of the split: a staff account granted the build permission
        // holds exactly that, and nothing about deciding on what it built.
        var effective = Permissions.EffectiveFor(Roles.Staff, [Permissions.BoqManage]);

        Assert.Contains(Permissions.BoqManage, effective);
        Assert.DoesNotContain(Permissions.BoqApprove, effective);
    }

    [Fact]
    public void Approving_is_a_grant_of_its_own_and_carries_nothing_else()
    {
        var effective = Permissions.EffectiveFor(Roles.Staff, [Permissions.BoqApprove]);

        Assert.Contains(Permissions.BoqApprove, effective);
        // Being able to answer a quotation is not being able to write one.
        Assert.DoesNotContain(Permissions.BoqManage, effective);
    }

    [Fact]
    public void An_admin_holds_both()
    {
        var effective = Permissions.EffectiveFor(Roles.Admin, []);

        Assert.Contains(Permissions.BoqManage, effective);
        Assert.Contains(Permissions.BoqApprove, effective);
    }

    // ===== Transitions =====

    [Fact]
    public async Task Submitting_hands_the_quotation_over_and_records_the_step()
    {
        var (context, boq) = await SeedAsync();
        var author = new FakeCurrentUser("Sara <sara@jamago.qa>");

        var result = await SubmitAsync(context, boq.Id, author);

        Assert.True(result.Succeeded);
        Assert.Equal(BoqStatus.Submitted, boq.Status);
        Assert.NotNull(boq.SubmittedAt);

        var step = Assert.Single(context.BoqApprovalEvents.ToList());
        Assert.Equal(BoqApprovalAction.Submitted, step.Action);
        Assert.Equal(author.UserId, step.ActorId);
        Assert.Equal("Sara <sara@jamago.qa>", step.ActorName);
    }

    [Fact]
    public async Task Approving_records_who_decided_and_when()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Submitted);
        var approver = new FakeCurrentUser("Khalid <khalid@jamago.qa>");

        var result = await ApproveAsync(context, boq.Id, approver);

        Assert.True(result.Succeeded);
        Assert.Equal(BoqStatus.Approved, boq.Status);
        Assert.Equal(approver.UserId, boq.ApprovedById);
        Assert.Equal("Khalid <khalid@jamago.qa>", boq.ApprovedByName);
        Assert.NotNull(boq.ApprovedAt);
    }

    [Fact]
    public async Task Rejecting_records_the_reason_where_the_author_will_read_it()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Submitted);
        var approver = new FakeCurrentUser("Khalid <khalid@jamago.qa>");

        var result = await RejectAsync(context, boq.Id, approver, "Switch is undersized for 24 cameras.");

        Assert.True(result.Succeeded);
        Assert.Equal(BoqStatus.Rejected, boq.Status);
        Assert.Equal("Switch is undersized for 24 cameras.", boq.RejectionReason);
        Assert.Equal("Khalid <khalid@jamago.qa>", boq.RejectedByName);
        Assert.NotNull(boq.RejectedAt);

        // And on the step too, so it survives the next submission clearing the
        // document's copy.
        var step = Assert.Single(context.BoqApprovalEvents.ToList());
        Assert.Equal(BoqApprovalAction.Rejected, step.Action);
        Assert.Equal("Switch is undersized for 24 cameras.", step.Reason);
    }

    [Fact]
    public async Task Only_a_submitted_quotation_can_be_decided()
    {
        var (context, boq) = await SeedAsync();

        var approved = await ApproveAsync(context, boq.Id, new FakeCurrentUser("Khalid"));
        var rejected = await RejectAsync(context, boq.Id, new FakeCurrentUser("Khalid"), "Too expensive.");

        Assert.False(approved.Succeeded);
        Assert.False(rejected.Succeeded);
        Assert.Equal(BoqStatus.Draft, boq.Status);
        Assert.Empty(context.BoqApprovalEvents.ToList());
    }

    [Fact]
    public async Task A_second_approver_is_told_the_decision_was_already_taken()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Submitted);
        await ApproveAsync(context, boq.Id, new FakeCurrentUser("Khalid <khalid@jamago.qa>"));

        // Two people working the same queue must not both come away believing
        // theirs was the decision.
        var second = await ApproveAsync(context, boq.Id, new FakeCurrentUser("Noor <noor@jamago.qa>"));

        Assert.False(second.Succeeded);
        // Named, so the second approver knows who to go and talk to.
        Assert.Contains("already approved by Khalid <khalid@jamago.qa>", Assert.Single(second.Errors));
        Assert.Equal("Khalid <khalid@jamago.qa>", boq.ApprovedByName);
    }

    [Fact]
    public async Task An_empty_quotation_cannot_be_submitted()
    {
        var context = NewContext();
        var boq = new Boq
        {
            Id = Guid.CreateVersion7(),
            BoqNumber = "JMG-00002",
            ProjectName = "Nothing on it",
            CreatedAt = Now,
        };
        context.Boqs.Add(boq);
        await context.SaveChangesAsync();

        var result = await SubmitAsync(context, boq.Id, new FakeCurrentUser("Sara"));

        Assert.False(result.Succeeded);
        Assert.Equal(BoqStatus.Draft, boq.Status);
    }

    // ===== Editing =====

    [Fact]
    public void A_quotation_stays_editable_until_it_is_approved()
    {
        Assert.True(BoqWorkflow.IsEditable(BoqStatus.Draft));
        // Still being written, just waiting on somebody. Whoever built it may
        // keep correcting it rather than withdrawing and re-sending.
        Assert.True(BoqWorkflow.IsEditable(BoqStatus.Submitted));
        // Reworking after a rejection is the reason the reason exists.
        Assert.True(BoqWorkflow.IsEditable(BoqStatus.Rejected));

        // An approval has to stay a statement about what was approved.
        Assert.False(BoqWorkflow.IsEditable(BoqStatus.Approved));
    }

    [Fact]
    public async Task A_submitted_quotation_may_be_corrected_by_its_author()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Submitted);

        var result = await new UpdateBoqCommandHandler(
            context, new FakeCurrentUser("Sara"), TimeProvider.System).Handle(
            new UpdateBoqCommand
            {
                Id = boq.Id,
                ProjectName = "Villa 22 (rate corrected)",
                Sections = [],
            },
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("Villa 22 (rate corrected)", boq.ProjectName);

        // It is still in the queue — correcting it is not withdrawing it — and
        // nothing goes in the trail, because no decision has been taken to
        // qualify.
        Assert.Equal(BoqStatus.Submitted, boq.Status);
        Assert.Empty(context.BoqApprovalEvents.ToList());
    }

    [Fact]
    public async Task An_approved_quotation_refuses_an_edit()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Approved);

        var result = await new UpdateBoqCommandHandler(
            context, new FakeCurrentUser("Sara"), TimeProvider.System).Handle(
            new UpdateBoqCommand
            {
                Id = boq.Id,
                ProjectName = "Villa 22 (reworked)",
                Sections = [],
            },
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains(
            "An approved quotation can only be edited by the super administrator or someone granted that permission.",
            result.Errors);
        Assert.Equal("Villa 22", boq.ProjectName);
    }

    [Fact]
    public async Task A_staff_member_granted_BoqAmend_may_amend_an_approved_quotation_without_being_super_admin()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Approved);
        var manager = new FakeCurrentUser("Fatima") { Granted = [Permissions.BoqAmend] };

        // The grant is what an admin hands out instead of the root account
        // itself — same rule, same requirement to say why, different actor.
        var result = await new UpdateBoqCommandHandler(context, manager, TimeProvider.System).Handle(
            new UpdateBoqCommand
            {
                Id = boq.Id,
                ProjectName = "Villa 22 (corrected)",
                Sections = [],
                AmendmentNote = "Manager corrected the discount after the client called.",
            },
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("Villa 22 (corrected)", boq.ProjectName);

        var step = Assert.Single(context.BoqApprovalEvents.ToList());
        Assert.Equal(BoqApprovalAction.Amended, step.Action);
        Assert.Equal("Fatima", step.ActorName);
    }

    [Fact]
    public async Task The_super_administrator_may_amend_an_approved_quotation()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Approved);
        var root = new FakeCurrentUser("Root <admin@jamago.qa>") { IsSuperAdmin = true };

        // Somebody has to be able to correct a signed-off document. The
        // alternative is deleting and rebuilding it, which loses the number, the
        // trail and the approval together.
        var result = await new UpdateBoqCommandHandler(context, root, TimeProvider.System).Handle(
            new UpdateBoqCommand
            {
                Id = boq.Id,
                ProjectName = "Villa 22 (corrected)",
                Sections = [],
                AmendmentNote = "Client's site address had a typo — corrected on request.",
            },
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("Villa 22 (corrected)", boq.ProjectName);

        // Recorded, not silent: the approval still stands, and so does the fact
        // that the document moved underneath it — including why.
        var step = Assert.Single(context.BoqApprovalEvents.ToList());
        Assert.Equal(BoqApprovalAction.Amended, step.Action);
        Assert.Equal("Root <admin@jamago.qa>", step.ActorName);
        Assert.Equal("Client's site address had a typo — corrected on request.", step.Reason);
    }

    [Fact]
    public async Task Amending_without_saying_why_is_refused()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Approved);
        var root = new FakeCurrentUser("Root <admin@jamago.qa>") { IsSuperAdmin = true };

        // Silently touching something everyone already signed off on is
        // exactly what requiring a reason exists to prevent — checked here,
        // in the handler, not left to the modal that asks for it.
        var result = await new UpdateBoqCommandHandler(context, root, TimeProvider.System).Handle(
            new UpdateBoqCommand { Id = boq.Id, ProjectName = "Villa 22 (corrected)", Sections = [] },
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("Say why this approved quotation is being changed.", result.Errors);

        // Not boq.ProjectName directly: the write already ran BuildAsync
        // against the tracked entity before this refusal, since knowing
        // whether the change was terms-only means comparing before and
        // after. Nothing reached SaveChangesAsync, so the database — a
        // fresh, untracked read of it — is the only thing that can actually
        // confirm nothing was persisted.
        var saved = await context.Boqs.AsNoTracking().FirstAsync(x => x.Id == boq.Id);
        Assert.Equal("Villa 22", saved.ProjectName);
        Assert.Empty(context.BoqApprovalEvents.ToList());
    }

    [Fact]
    public async Task An_amendment_names_the_items_it_changed_alongside_the_reason()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Approved);
        var carriedLineId = boq.Sections.Single().Lines.Single().Id;
        var root = new FakeCurrentUser("Root <admin@jamago.qa>") { IsSuperAdmin = true };

        var camera = new Camera
        {
            Id = Guid.CreateVersion7(),
            ItemName = "APC 42U Server Rack Cabinet",
            Brand = "APC",
            Category = ProductCategory.Storage,
            Uom = UnitOfMeasurement.Piece,
            Rate = 1200m,
        };
        context.Cameras.Add(camera);
        await context.SaveChangesAsync();

        await new UpdateBoqCommandHandler(context, root, TimeProvider.System).Handle(
            new UpdateBoqCommand
            {
                Id = boq.Id,
                ProjectName = "Villa 22",
                AmendmentNote = "Client asked for a rack to be added after sign-off.",
                Sections =
                [
                    new BoqSectionInput
                    {
                        Title = BoqSectionTitles.MainCctv,
                        Lines =
                        [
                            new BoqLineInput { Id = carriedLineId, Quantity = 1 },
                            new BoqLineInput { CameraId = camera.Id, Quantity = 1 },
                        ],
                    },
                ],
            },
            CancellationToken.None);

        var step = Assert.Single(context.BoqApprovalEvents.ToList());
        Assert.Equal(BoqApprovalAction.Amended, step.Action);
        Assert.Equal(
            "Client asked for a rack to be added after sign-off. (Added APC 42U Server Rack Cabinet)",
            step.Reason);
    }

    [Fact]
    public async Task Amending_only_the_terms_and_conditions_needs_no_reason_at_all()
    {
        // Everything else — project name, the one line, its quantity —
        // stays exactly as seeded, so the only thing IsElseUnchanged has to
        // find unchanged is genuinely everything.
        var (context, boq) = await SeedAsync(BoqStatus.Approved);
        var carriedLineId = boq.Sections.Single().Lines.Single().Id;
        var root = new FakeCurrentUser("Root <admin@jamago.qa>") { IsSuperAdmin = true };

        var result = await new UpdateBoqCommandHandler(context, root, TimeProvider.System).Handle(
            new UpdateBoqCommand
            {
                Id = boq.Id,
                ProjectName = "Villa 22",
                TermsAndConditions = "30% advance payment with the LPO, 60% upon delivery, 10% upon completion.",
                Sections =
                [
                    new BoqSectionInput
                    {
                        Title = BoqSectionTitles.MainCctv,
                        Lines = [new BoqLineInput { Id = carriedLineId, Quantity = 1 }],
                    },
                ],
            },
            CancellationToken.None);

        Assert.True(result.Succeeded);
        var step = Assert.Single(context.BoqApprovalEvents.ToList());
        Assert.Equal(BoqApprovalAction.Amended, step.Action);
        Assert.Equal("Terms & Conditions updated.", step.Reason);
    }

    [Fact]
    public async Task A_terms_change_alongside_an_item_change_still_needs_a_reason()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Approved);
        var root = new FakeCurrentUser("Root <admin@jamago.qa>") { IsSuperAdmin = true };

        var camera = new Camera
        {
            Id = Guid.CreateVersion7(),
            ItemName = "APC 42U Server Rack Cabinet",
            Brand = "APC",
            Category = ProductCategory.Storage,
            Uom = UnitOfMeasurement.Piece,
            Rate = 1200m,
        };
        context.Cameras.Add(camera);
        await context.SaveChangesAsync();

        var result = await new UpdateBoqCommandHandler(context, root, TimeProvider.System).Handle(
            new UpdateBoqCommand
            {
                Id = boq.Id,
                ProjectName = "Villa 22",
                TermsAndConditions = "30% advance payment with the LPO, 60% upon delivery, 10% upon completion.",
                Sections =
                [
                    new BoqSectionInput
                    {
                        Title = BoqSectionTitles.MainCctv,
                        Lines = [new BoqLineInput { CameraId = camera.Id, Quantity = 1 }],
                    },
                ],
            },
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("Say why this approved quotation is being changed.", result.Errors);
    }

    [Fact]
    public async Task An_amendment_notes_a_terms_and_conditions_change_alongside_an_item_change_and_the_reason()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Approved);
        var carriedLineId = boq.Sections.Single().Lines.Single().Id;
        var root = new FakeCurrentUser("Root <admin@jamago.qa>") { IsSuperAdmin = true };

        var camera = new Camera
        {
            Id = Guid.CreateVersion7(),
            ItemName = "APC 42U Server Rack Cabinet",
            Brand = "APC",
            Category = ProductCategory.Storage,
            Uom = UnitOfMeasurement.Piece,
            Rate = 1200m,
        };
        context.Cameras.Add(camera);
        await context.SaveChangesAsync();

        await new UpdateBoqCommandHandler(context, root, TimeProvider.System).Handle(
            new UpdateBoqCommand
            {
                Id = boq.Id,
                ProjectName = "Villa 22",
                AmendmentNote = "Client renegotiated the advance payment after sign-off.",
                TermsAndConditions = "30% advance payment with the LPO, 60% upon delivery, 10% upon completion.",
                Sections =
                [
                    new BoqSectionInput
                    {
                        Title = BoqSectionTitles.MainCctv,
                        Lines =
                        [
                            new BoqLineInput { Id = carriedLineId, Quantity = 1 },
                            new BoqLineInput { CameraId = camera.Id, Quantity = 1 },
                        ],
                    },
                ],
            },
            CancellationToken.None);

        var step = Assert.Single(context.BoqApprovalEvents.ToList());
        Assert.Equal(
            "Client renegotiated the advance payment after sign-off. "
                + "(Added APC 42U Server Rack Cabinet; Terms & Conditions updated)",
            step.Reason);
    }

    [Fact]
    public async Task An_ordinary_edit_records_nothing()
    {
        var (context, boq) = await SeedAsync();

        // Only an amendment after a decision is worth a line in the trail.
        // Every draft save is not history, it is typing.
        await new UpdateBoqCommandHandler(
            context, new FakeCurrentUser("Sara"), TimeProvider.System).Handle(
            new UpdateBoqCommand
            {
                Id = boq.Id,
                ProjectName = "Villa 22 again",
                Sections = [],
            },
            CancellationToken.None);

        Assert.Empty(context.BoqApprovalEvents.ToList());
    }

    [Fact]
    public async Task Reworking_a_rejected_quotation_is_recorded_as_its_own_step()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Rejected);
        var author = new FakeCurrentUser("Sara <sara@jamago.qa>");

        // The approver — and anyone else looking at the trail — should be able
        // to see that a rework happened and who made it, not just that the
        // quotation eventually came back submitted.
        await new UpdateBoqCommandHandler(context, author, TimeProvider.System).Handle(
            new UpdateBoqCommand { Id = boq.Id, ProjectName = "Villa 22 (fixed)", Sections = [] },
            CancellationToken.None);

        var step = Assert.Single(context.BoqApprovalEvents.ToList());
        Assert.Equal(BoqApprovalAction.Revised, step.Action);
        Assert.Equal("Sara <sara@jamago.qa>", step.ActorName);
        // It is still Rejected — a rework is not itself a re-submission.
        Assert.Equal(BoqStatus.Rejected, boq.Status);
    }

    [Fact]
    public async Task Every_pass_at_a_rejected_quotation_gets_its_own_timestamped_step()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Rejected);
        var author = new FakeCurrentUser("Sara <sara@jamago.qa>");

        // Three separate saves before it is ever re-submitted — the question
        // this answers is "how many times, and when", not just "did it change".
        for (var i = 1; i <= 3; i++)
        {
            await new UpdateBoqCommandHandler(context, author, TimeProvider.System).Handle(
                new UpdateBoqCommand { Id = boq.Id, ProjectName = $"Villa 22 (pass {i})", Sections = [] },
                CancellationToken.None);
        }

        var revisions = context.BoqApprovalEvents
            .Where(e => e.Action == BoqApprovalAction.Revised)
            .ToList();

        Assert.Equal(3, revisions.Count);
        Assert.All(revisions, e => Assert.NotEqual(default, e.CreatedAt));
    }

    [Fact]
    public async Task Adding_an_item_during_rework_names_it_in_the_trail()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Rejected);
        var carriedLineId = boq.Sections.Single().Lines.Single().Id;

        var camera = new Camera
        {
            Id = Guid.CreateVersion7(),
            ItemName = "DS-2CD2143G2-I NVR",
            Brand = "Hikvision",
            Category = ProductCategory.Storage,
            Uom = UnitOfMeasurement.Piece,
            Rate = 950m,
        };
        context.Cameras.Add(camera);
        await context.SaveChangesAsync();

        // The existing line is carried forward unchanged (no CameraId — it
        // predates the catalogue lookup, same as SeedAsync builds it); the
        // second line is the item staff actually added during the rework.
        await new UpdateBoqCommandHandler(
            context, new FakeCurrentUser("Sara <sara@jamago.qa>"), TimeProvider.System).Handle(
            new UpdateBoqCommand
            {
                Id = boq.Id,
                ProjectName = "Villa 22",
                Sections =
                [
                    new BoqSectionInput
                    {
                        Title = BoqSectionTitles.MainCctv,
                        Lines =
                        [
                            new BoqLineInput { Id = carriedLineId, Quantity = 1 },
                            new BoqLineInput { CameraId = camera.Id, Quantity = 1 },
                        ],
                    },
                ],
            },
            CancellationToken.None);

        var step = Assert.Single(context.BoqApprovalEvents.ToList());
        Assert.Equal(BoqApprovalAction.Revised, step.Action);
        Assert.Equal("Added DS-2CD2143G2-I NVR", step.Reason);
    }

    // ===== The trail =====

    [Fact]
    public async Task A_rework_keeps_every_step_including_the_rejection()
    {
        var (context, boq) = await SeedAsync();
        var author = new FakeCurrentUser("Sara <sara@jamago.qa>");
        var approver = new FakeCurrentUser("Khalid <khalid@jamago.qa>");

        await SubmitAsync(context, boq.Id, author);
        await RejectAsync(context, boq.Id, approver, "Switch is undersized for 24 cameras.");
        await SubmitAsync(context, boq.Id, author);
        await ApproveAsync(context, boq.Id, approver);

        var trail = context.BoqApprovalEvents.OrderBy(e => e.CreatedAt).ToList();

        Assert.Equal(
            [
                BoqApprovalAction.Submitted,
                BoqApprovalAction.Rejected,
                BoqApprovalAction.Submitted,
                BoqApprovalAction.Approved,
            ],
            trail.Select(e => e.Action));

        // The document has moved on — it is approved, and no longer carries the
        // rejection — but the rejection and its reason are still on the record.
        Assert.Equal(BoqStatus.Approved, boq.Status);
        Assert.Null(boq.RejectionReason);
        Assert.Equal(
            "Switch is undersized for 24 cameras.",
            trail.Single(e => e.Action == BoqApprovalAction.Rejected).Reason);
    }

    [Fact]
    public async Task Re_submitting_clears_the_rejection_from_the_document()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Submitted);
        await RejectAsync(context, boq.Id, new FakeCurrentUser("Khalid"), "Wrong camera model.");

        await SubmitAsync(context, boq.Id, new FakeCurrentUser("Sara"));

        // It is waiting again, not still rejected: a queue that shows both is a
        // queue nobody can work from.
        Assert.Equal(BoqStatus.Submitted, boq.Status);
        Assert.Null(boq.RejectionReason);
        Assert.Null(boq.RejectedByName);
        Assert.Null(boq.RejectedAt);
    }

    // ===== The reason =====

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no")]
    public void A_rejection_without_a_usable_reason_is_refused(string? reason)
    {
        // Enforced on the server, not only by the modal that asks for it:
        // "rejected" on its own tells the person reworking it nothing.
        var result = new RejectBoqCommandValidator()
            .Validate(new RejectBoqCommand { Id = Guid.NewGuid(), Reason = reason });

        Assert.False(result.IsValid);
    }

    [Fact]
    public void A_reason_that_says_something_passes()
    {
        var result = new RejectBoqCommandValidator()
            .Validate(new RejectBoqCommand
            {
                Id = Guid.NewGuid(),
                Reason = "Switch is undersized for 24 cameras.",
            });

        Assert.True(result.IsValid);
    }

    // ===== Revision box =====

    private static UpdateBoqCommand Edit(Guid id, int? revision, string? note = null) =>
        new() { Id = id, ProjectName = "Villa 22", Sections = [], RevisionNumber = revision, AmendmentNote = note };

    [Fact]
    public async Task A_quotation_starts_at_revision_1_and_an_edit_that_leaves_it_alone_keeps_it()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Draft);
        Assert.Equal(0, boq.RevisionNumber);

        var result = await new UpdateBoqCommandHandler(context, new FakeCurrentUser("Sara"), TimeProvider.System)
            .Handle(Edit(boq.Id, null), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(0, boq.RevisionNumber);
    }

    [Fact]
    public async Task Typing_a_revision_on_a_draft_sets_it()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Draft);

        var result = await new UpdateBoqCommandHandler(context, new FakeCurrentUser("Sara"), TimeProvider.System)
            .Handle(Edit(boq.Id, 3), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(3, boq.RevisionNumber);
    }

    [Fact]
    public async Task Amending_an_approved_quotation_still_adds_one_when_the_box_is_left_alone()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Approved);
        var manager = new FakeCurrentUser("Fatima") { Granted = [Permissions.BoqAmend] };

        // The page always sends the box's current value; unchanged means "I did not touch it".
        var result = await new UpdateBoqCommandHandler(context, manager, TimeProvider.System)
            .Handle(Edit(boq.Id, 0, "Corrected the discount."), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(1, boq.RevisionNumber);
    }

    [Fact]
    public async Task Amending_with_a_revision_typed_in_wins_over_the_automatic_one()
    {
        var (context, boq) = await SeedAsync(BoqStatus.Approved);
        var manager = new FakeCurrentUser("Fatima") { Granted = [Permissions.BoqAmend] };

        var result = await new UpdateBoqCommandHandler(context, manager, TimeProvider.System)
            .Handle(Edit(boq.Id, 5, "Re-issued after the site visit."), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(5, boq.RevisionNumber);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(999, true)]
    [InlineData(-1, false)]
    [InlineData(-2, false)]
    [InlineData(1000, false)]
    public void The_revision_must_be_a_whole_number_from_1_to_999(int revision, bool valid)
    {
        var result = new CreateBoqCommandValidator().Validate(new CreateBoqCommand
        {
            ProjectName = "Villa 22",
            RevisionNumber = revision,
            Sections = [new BoqSectionInput { Title = BoqSectionTitles.MainCctv, Lines = [new BoqLineInput { CameraId = Guid.NewGuid(), Quantity = 1 }] }],
        });

        Assert.Equal(valid, !result.Errors.Any(e => e.PropertyName == nameof(CreateBoqCommand.RevisionNumber)));
    }
}

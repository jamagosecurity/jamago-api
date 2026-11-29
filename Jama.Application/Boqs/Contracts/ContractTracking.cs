using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Domain.Entities;
using Jama.Domain.Enums;

namespace Jama.Application.Boqs.Contracts;

/// <summary>
/// The contract register's rules: a contract exists once it has been created, and every create and change is
/// recorded with who did it, so the register can show who made each contract and who changed it last.
/// </summary>
internal static class ContractTracking
{
    /// <summary>Whether this quotation's contract has been made. Approved quotations without one show as
    /// "not done" in the register.</summary>
    internal static bool IsCreated(Boq boq) => boq.ContractCreatedAt is not null;

    /// <summary>Quotation builders and approvers (and administrators) create and edit contracts. Everyone else in
    /// the office may only read a contract once it exists.</summary>
    internal static bool CanManage(ICurrentUser actor) =>
        actor.Role == Roles.Admin || actor.Has(Permissions.BoqManage) || actor.Has(Permissions.BoqApprove);

    /// <summary>Marks the contract created (the first time) or changed (every time after), and logs the step.</summary>
    internal static ContractChangeAction Record(Boq boq, ICurrentUser actor, IApplicationDbContext context, DateTime now)
    {
        var who = string.IsNullOrWhiteSpace(actor.DisplayName) ? "Staff" : actor.DisplayName!.Trim();
        ContractChangeAction action;
        if (!IsCreated(boq))
        {
            boq.ContractCreatedAt = now;
            boq.ContractCreatedById = actor.UserId;
            boq.ContractCreatedByName = who;
            action = ContractChangeAction.Created;
        }
        else
        {
            boq.ContractUpdatedAt = now;
            boq.ContractUpdatedById = actor.UserId;
            boq.ContractUpdatedByName = who;
            action = ContractChangeAction.Updated;
        }

        context.ContractChanges.Add(new ContractChange
        {
            BoqId = boq.Id,
            BoqNumber = boq.BoqNumber,
            Action = action,
            ById = actor.UserId,
            ByName = who,
            CreatedAt = now,
        });
        return action;
    }
}

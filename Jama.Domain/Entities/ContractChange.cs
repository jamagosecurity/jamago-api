using Jama.Domain.Enums;

namespace Jama.Domain.Entities;

/// <summary>
/// One step in a contract's life: created, or changed, with who did it. <see cref="BaseEntity.CreatedAt"/> is when.
/// Every office account can see the contract register, so it shows who made each contract and who changed it.
///
/// No foreign key on purpose, the same as the inventory change log: the trail outlives the quotation and keeps the
/// quotation number as it was.
/// </summary>
public class ContractChange : BaseEntity
{
    public Guid BoqId { get; set; }
    public string BoqNumber { get; set; } = string.Empty;
    public ContractChangeAction Action { get; set; }
    public Guid ById { get; set; }
    public string ByName { get; set; } = string.Empty;
}

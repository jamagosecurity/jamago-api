namespace Jama.Application.Common;

/// <summary>
/// Policy names that are not derived from <see cref="Permissions"/>.
///
/// Permissions answer "what may you do once you are in your portal", and every
/// Admin holds all of them. That makes them the wrong tool for an action no
/// ordinary administrator should reach, so those get a policy of their own.
/// </summary>
public static class AuthorizationPolicies
{
    /// <summary>
    /// The single seeded root administrator, identified by AdminSeed:Email rather
    /// than by role — there is exactly one root account and the role list is
    /// deliberately coarse. Guards actions that destroy data outright.
    /// </summary>
    public const string SuperAdmin = "superadmin";

    /// <summary>
    /// Reading quotations, satisfied by EITHER the build grant or the approve
    /// grant.
    ///
    /// An approver has to open the document to decide on it, and building
    /// quotations is not part of that job. Without this the only way to let
    /// somebody approve would be to also let them write — which is the division
    /// the approve grant exists to make.
    ///
    /// Composite, so deliberately not in <see cref="Permissions.All"/>: it is
    /// not a thing an admin ticks, it is two things that both open the door.
    /// </summary>
    public const string BoqRead = "boq.read";

    /// <summary>Building a quotation: boq.manage (both panels) OR projectboq.manage (the Non-MOI &amp; Villa panel only).
    /// Which panel a projects-only account may touch is enforced per request by QuoteBookFilters.</summary>
    public const string BoqBuild = "boq.build";

    /// <summary>Changing stock items: camera.manage (both inventories) OR projectinventory.manage (the Non-MOI &amp;
    /// Villa inventory only). Which inventory is enforced per request by QuoteBookFilters.</summary>
    public const string InventoryEdit = "inventory.edit";

    /// <summary>Reading drawings, satisfied by EITHER drawing.manage or
    /// drawing.approve — an approver has to open the document to decide on it.
    /// Mirrors <see cref="BoqRead"/>.</summary>
    public const string DrawingRead = "drawing.read";

    /// <summary>Adding items to the Non-MOI inventory and changing their details or price: the Non-MOI office
    /// (nonmoijob.manage) OR any Non-MOI technician (nonmoijob.work). Deleting stays with the office.</summary>
    public const string NonMoiCatalogueEdit = "nonmoi.catalogue.edit";

    /// <summary>
    /// The contract register and an approved quotation's contract: every office account (administrators and staff),
    /// whatever their grants. Clients and technicians are not office accounts and never see other people's
    /// contracts. Creating and editing a contract still needs the quotation grants.
    /// </summary>
    public const string ContractRead = "contract.read";

    /// <summary>Browsing reports and their media is available to every staff member and survey worker.</summary>
    public const string SiteVisitRead = "sitevisit.read";

    /// <summary>Working on reports requires a technician, an administrator or a site visit grant.</summary>
    public const string SiteVisitAccess = "sitevisit.access";

    /// <summary>Company mail: any office account may ask; which mailboxes each person reaches is decided per request
    /// (administrators and mail.read holders: all; everyone else: their own mailbox from their profile).</summary>
    public const string MailAccess = "mail.access";
}

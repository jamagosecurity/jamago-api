namespace Jama.Domain.Enums;

/// <summary>
/// Which quotation panel a quotation belongs to. MOI quotations (the original
/// panel, numbered JMG-) and the separate Non-MOI &amp; Villa panel (numbered
/// JMP-) share all the machinery — sections, PDF, approval, revisions,
/// proforma — but are listed, numbered and priced apart.
/// </summary>
public enum BoqKind
{
    Moi = 0,
    NonMoi = 1,
    Villa = 2,
}

/// <summary>Which stock inventory an item belongs to. MOI quotations price from
/// the MOI inventory; Non-MOI and Villa quotations from their own.</summary>
public enum InventoryCatalogue
{
    Moi = 0,
    Projects = 1,
}

public static class QuoteBooks
{
    public static InventoryCatalogue CatalogueFor(BoqKind kind) =>
        kind == BoqKind.Moi ? InventoryCatalogue.Moi : InventoryCatalogue.Projects;

    public static bool IsProjects(BoqKind kind) => kind != BoqKind.Moi;
}

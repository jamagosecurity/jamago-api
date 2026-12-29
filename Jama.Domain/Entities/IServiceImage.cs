namespace Jama.Domain.Entities;

/// <summary>A picture of a service on a price list (Non-MOI or MOI): the same metadata either way.</summary>
public interface IServiceImage
{
    Guid Id { get; set; }
    Guid CatalogueItemId { get; set; }
    string FileName { get; set; }
    string StorageKey { get; set; }
    string ContentType { get; set; }
    long SizeBytes { get; set; }
    int SortOrder { get; set; }
    DateTime CreatedAt { get; set; }
}

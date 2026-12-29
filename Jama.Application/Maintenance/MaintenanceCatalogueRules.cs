using FluentValidation;
using Jama.Domain.Enums;
using Jama.Application.Common.Interfaces;
using Jama.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Maintenance;

/// <summary>The fields of a price-list service form (Non-MOI and MOI lists, create and update).</summary>
public abstract record PriceListItemFields
{
    public string? Category { get; init; }
    public string? Name { get; init; }
    public string? DescriptionEn { get; init; }
    public string? DescriptionAr { get; init; }
    public decimal Price { get; init; }
}

/// <summary>The rules every price-list service form follows.</summary>
internal static class PriceListItemRules
{
    internal static void AddRulesTo<T>(AbstractValidator<T> validator, int categoryMaxLength, decimal priceMax) where T : PriceListItemFields
    {
        validator.RuleFor(x => x.Category)
            .NotEmpty().WithMessage("Choose a category, or create one.")
            .MaximumLength(categoryMaxLength)
            .WithMessage($"A category name must be {categoryMaxLength} characters or fewer.");
        validator.RuleFor(x => x.Name).NotEmpty().WithMessage("Give the service a name.").MaximumLength(200);
        validator.RuleFor(x => x.DescriptionEn).MaximumLength(500);
        validator.RuleFor(x => x.DescriptionAr).MaximumLength(500);
        validator.RuleFor(x => x.Price)
            .GreaterThanOrEqualTo(0m).WithMessage("A price cannot be negative.")
            .LessThanOrEqualTo(priceMax)
            .WithMessage($"A price must be {priceMax:N2} or less.");
    }
}

internal static class MaintenanceCatalogueRules
{
    internal const decimal PriceMax = 999_999.99m;

    /// <summary>Where the API serves a service picture's bytes from.</summary>
    internal static string ImageUrl(Guid imageId) => $"/api/maintenance/issue-catalogue/images/{imageId}";

    internal static MaintenanceImageDto ToDto(MaintenanceCatalogueImage image) =>
        new(image.Id, image.FileName, image.ContentType, image.SizeBytes, image.SortOrder, ImageUrl(image.Id));

    /// <summary>Needs <c>Images</c> loaded, or the service shows none.</summary>
    internal static MaintenanceIssueOptionDto ToDto(MaintenanceCatalogueItem item) =>
        new(item.Id, item.Category, item.Name, item.DescriptionEn, item.DescriptionAr, item.Price,
            item.Images.OrderBy(i => i.SortOrder).Select(ToDto).ToList())
        {
            AddedByName = item.AddedByName,
            PriceChangedByName = item.PriceChangedByName,
            PriceChangedAt = item.PriceChangedAt,
        };

    /// <summary>Records one change to the inventory, with who made it.</summary>
    internal static void Log(
        IApplicationDbContext context, MaintenanceCatalogueItem item, CatalogueChangeAction action, ICurrentUser actor,
        DateTime at, decimal? oldPrice = null, decimal? newPrice = null) =>
        context.MaintenanceCatalogueChanges.Add(new MaintenanceCatalogueChange
        {
            Id = Guid.CreateVersion7(),
            ItemId = item.Id,
            ItemName = item.Name,
            Action = action,
            OldPrice = oldPrice,
            NewPrice = newPrice,
            ById = actor.UserId,
            ByName = actor.DisplayName ?? "Unknown",
            CreatedAt = at,
        });

    /// <summary>The stored category for what the caller typed or picked — a
    /// custom name takes the casing of the one already on the list.</summary>
    internal static async Task<string> ResolveCategoryAsync(
        IApplicationDbContext context, string? raw, CancellationToken cancellationToken)
    {
        var known = await context.MaintenanceCatalogueItems
            .Select(i => i.Category).Distinct().ToListAsync(cancellationToken);
        return MaintenanceCategories.Normalize(raw, known);
    }

    internal static string? Clean(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>Whether another service in the category already has this name
    /// — compared case-insensitively, so "Cable cut" and "cable cut" cannot
    /// both sit on the list at different prices.</summary>
    internal static Task<bool> NameTakenAsync(
        IApplicationDbContext context, string category, string name, Guid? exceptId,
        CancellationToken cancellationToken)
    {
        var lowered = name.ToLower();
        return context.MaintenanceCatalogueItems.AnyAsync(
            i => i.Category == category && i.Name.ToLower() == lowered && i.Id != exceptId,
            cancellationToken);
    }
}

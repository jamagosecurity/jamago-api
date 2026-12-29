using FluentValidation;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Maintenance;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.MoiJobs.Services;

/// <summary>Renames or reprices a service on the MOI price list. Tickets
/// already raised keep the name and price they were written with — each line
/// copies them — so this only changes what new tickets are charged.</summary>
public sealed record UpdateMoiServiceItemCommand : PriceListItemFields, IRequest<ApiResult<MaintenanceIssueOptionDto>>
{
    /// <summary>Set from the route by the endpoint.</summary>
    public Guid Id { get; init; }
}

public sealed class UpdateMoiServiceItemCommandValidator : AbstractValidator<UpdateMoiServiceItemCommand>
{
    public UpdateMoiServiceItemCommandValidator() => PriceListItemRules.AddRulesTo(this, MoiServiceCategories.MaxLength, MoiServiceRules.PriceMax);
}

public sealed class UpdateMoiServiceItemCommandHandler(IApplicationDbContext context)
    : IRequestHandler<UpdateMoiServiceItemCommand, ApiResult<MaintenanceIssueOptionDto>>
{
    public async Task<ApiResult<MaintenanceIssueOptionDto>> Handle(
        UpdateMoiServiceItemCommand request, CancellationToken cancellationToken)
    {
        var item = await context.MoiServiceItems
            .Include(i => i.Images)
            .FirstOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (item is null)
            return ApiResult<MaintenanceIssueOptionDto>.Failure("Service not found.");

        var name = request.Name!.Trim();
        var category = await MoiServiceRules.ResolveCategoryAsync(context, request.Category, cancellationToken);
        if (await MoiServiceRules.NameTakenAsync(context, category, name, item.Id, cancellationToken))
            return ApiResult<MaintenanceIssueOptionDto>.Failure($"\"{name}\" is already on the list in this category.");

        // Moved to another category: it joins the end of that one's list.
        if (item.Category != category)
        {
            var last = await context.MoiServiceItems
                .Where(i => i.Category == category)
                .MaxAsync(i => (int?)i.SortOrder, cancellationToken);
            item.Category = category;
            item.SortOrder = (last ?? -1) + 1;
        }

        item.Name = name;
        item.DescriptionEn = MoiServiceRules.Clean(request.DescriptionEn);
        item.DescriptionAr = MoiServiceRules.Clean(request.DescriptionAr);
        item.Price = request.Price;
        item.UpdatedAt = DateTime.UtcNow;
        await context.SaveChangesAsync(cancellationToken);

        return ApiResult<MaintenanceIssueOptionDto>.Success(MoiServiceRules.ToDto(item));
    }
}

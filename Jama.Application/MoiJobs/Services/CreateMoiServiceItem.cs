using FluentValidation;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Domain.Entities;
using Jama.Application.Maintenance;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.MoiJobs.Services;

/// <summary>Adds a service to the MOI price list, at the end of its
/// category. Gated on maintenance.manage at the endpoint.</summary>
public sealed record CreateMoiServiceItemCommand : PriceListItemFields, IRequest<ApiResult<MaintenanceIssueOptionDto>>;

public sealed class CreateMoiServiceItemCommandValidator : AbstractValidator<CreateMoiServiceItemCommand>
{
    public CreateMoiServiceItemCommandValidator() => PriceListItemRules.AddRulesTo(this, MoiServiceCategories.MaxLength, MoiServiceRules.PriceMax);
}

public sealed class CreateMoiServiceItemCommandHandler(IApplicationDbContext context)
    : IRequestHandler<CreateMoiServiceItemCommand, ApiResult<MaintenanceIssueOptionDto>>
{
    public async Task<ApiResult<MaintenanceIssueOptionDto>> Handle(
        CreateMoiServiceItemCommand request, CancellationToken cancellationToken)
    {
        var name = request.Name!.Trim();
        var category = await MoiServiceRules.ResolveCategoryAsync(context, request.Category, cancellationToken);
        if (await MoiServiceRules.NameTakenAsync(context, category, name, null, cancellationToken))
            return ApiResult<MaintenanceIssueOptionDto>.Failure($"\"{name}\" is already on the list in this category.");

        var last = await context.MoiServiceItems
            .Where(i => i.Category == category)
            .MaxAsync(i => (int?)i.SortOrder, cancellationToken);

        var item = new MoiServiceItem
        {
            Id = Guid.CreateVersion7(),
            Category = category,
            Name = name,
            DescriptionEn = MoiServiceRules.Clean(request.DescriptionEn),
            DescriptionAr = MoiServiceRules.Clean(request.DescriptionAr),
            Price = request.Price,
            SortOrder = (last ?? -1) + 1,
        };

        context.MoiServiceItems.Add(item);
        await context.SaveChangesAsync(cancellationToken);

        return ApiResult<MaintenanceIssueOptionDto>.Success(MoiServiceRules.ToDto(item));
    }
}

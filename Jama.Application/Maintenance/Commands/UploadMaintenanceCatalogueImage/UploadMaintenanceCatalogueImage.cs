using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Maintenance.Commands.UploadMaintenanceCatalogueImage;

/// <summary>Adds a picture to a service on the Non-MOI price list (see <see cref="ServiceImageUpload"/>).</summary>
public sealed record UploadMaintenanceCatalogueImageCommand : ServiceImageUpload, IRequest<ApiResult<MaintenanceImageDto>>;

public sealed class UploadMaintenanceCatalogueImageCommandValidator : ServiceImageUploadValidator<UploadMaintenanceCatalogueImageCommand>;

public sealed class UploadMaintenanceCatalogueImageCommandHandler(
    IApplicationDbContext context,
    IFileStorage storage,
    TimeProvider timeProvider)
    : IRequestHandler<UploadMaintenanceCatalogueImageCommand, ApiResult<MaintenanceImageDto>>
{
    public async Task<ApiResult<MaintenanceImageDto>> Handle(
        UploadMaintenanceCatalogueImageCommand request, CancellationToken cancellationToken)
    {
        var item = await context.MaintenanceCatalogueItems
            .Include(x => x.Images)
            .FirstOrDefaultAsync(x => x.Id == request.ItemId, cancellationToken);
        if (item is null)
            return ApiResult<MaintenanceImageDto>.Failure("Service not found.");

        var stored = await ServiceImageStore.StoreAsync(
            request, item.Id, item.Images, storage, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        if (!stored.Succeeded)
            return ApiResult<MaintenanceImageDto>.Failure(stored.Errors);

        context.MaintenanceCatalogueImages.Add(stored.Data!);
        await context.SaveChangesAsync(cancellationToken);
        return ApiResult<MaintenanceImageDto>.Success(MaintenanceCatalogueRules.ToDto(stored.Data!));
    }
}

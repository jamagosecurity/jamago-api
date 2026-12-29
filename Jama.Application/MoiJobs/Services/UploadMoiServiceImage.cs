using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Maintenance;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.MoiJobs.Services;

/// <summary>Adds a picture to a service on the MOI price list (see <see cref="ServiceImageUpload"/>).</summary>
public sealed record UploadMoiServiceImageCommand : ServiceImageUpload, IRequest<ApiResult<MaintenanceImageDto>>;

public sealed class UploadMoiServiceImageCommandValidator : ServiceImageUploadValidator<UploadMoiServiceImageCommand>;

public sealed class UploadMoiServiceImageCommandHandler(
    IApplicationDbContext context,
    IFileStorage storage,
    TimeProvider timeProvider)
    : IRequestHandler<UploadMoiServiceImageCommand, ApiResult<MaintenanceImageDto>>
{
    public async Task<ApiResult<MaintenanceImageDto>> Handle(
        UploadMoiServiceImageCommand request, CancellationToken cancellationToken)
    {
        var item = await context.MoiServiceItems
            .Include(x => x.Images)
            .FirstOrDefaultAsync(x => x.Id == request.ItemId, cancellationToken);
        if (item is null)
            return ApiResult<MaintenanceImageDto>.Failure("Service not found.");

        var stored = await ServiceImageStore.StoreAsync(
            request, item.Id, item.Images, storage, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        if (!stored.Succeeded)
            return ApiResult<MaintenanceImageDto>.Failure(stored.Errors);

        context.MoiServiceImages.Add(stored.Data!);
        await context.SaveChangesAsync(cancellationToken);
        return ApiResult<MaintenanceImageDto>.Success(MoiServiceRules.ToDto(stored.Data!));
    }
}

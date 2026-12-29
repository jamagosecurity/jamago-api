using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Domain.Entities;
using Jama.Domain.Enums;
using MediatR;

namespace Jama.Application.Cameras.Commands.CreateCamera;

public sealed record CreateCameraCommand : CameraFields, IRequest<ApiResult<CameraDto>>
{
    /// <summary>Which inventory the item goes into. Defaults to the MOI one.</summary>
    public InventoryCatalogue Catalogue { get; init; }
}

public sealed class CreateCameraCommandHandler(
    IApplicationDbContext context,
    ICurrentUser actor,
    TimeProvider timeProvider)
    : IRequestHandler<CreateCameraCommand, ApiResult<CameraDto>>
{
    public async Task<ApiResult<CameraDto>> Handle(
        CreateCameraCommand request,
        CancellationToken cancellationToken)
    {
        var brand = CameraRules.NormalizeBrand(request.Brand);
        var modelNo = CameraRules.NormalizeModelNo(request.ModelNo);

        if (await CameraRules.ExistsAsync(context, request.Catalogue, brand, request.Type, modelNo, null, cancellationToken))
            return ApiResult<CameraDto>.Failure(CameraRules.DuplicateMessage(brand, request.Type, modelNo));

        var camera = new Camera
        {
            Catalogue = request.Catalogue,
            Id = Guid.CreateVersion7(),
            CreatedAt = timeProvider.GetUtcNow().UtcDateTime,
        };

        CameraWriter.Apply(camera, request, actor.Has(Permissions.CostView));

        context.Cameras.Add(camera);
        await context.SaveChangesAsync(cancellationToken);

        return ApiResult<CameraDto>.Success(CameraMappings.ToDto(camera));
    }
}

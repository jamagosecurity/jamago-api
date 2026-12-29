using FluentValidation;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Domain.Entities;

namespace Jama.Application.Maintenance;

/// <summary>A picture for a service on a price list (Non-MOI or MOI). Same rules as a stock item's pictures:
/// jpg/png/webp, 5 MB, checked against the file's own bytes. Gated on the list's manage permission at the endpoint.</summary>
public abstract record ServiceImageUpload
{
    public Guid ItemId { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public Stream Content { get; init; } = Stream.Null;
}

public abstract class ServiceImageUploadValidator<T> : AbstractValidator<T> where T : ServiceImageUpload
{
    private const long MaxBytes = 5L * 1024 * 1024;
    private static readonly string[] AllowedExtensions = [".jpg", ".jpeg", ".png", ".webp"];

    protected ServiceImageUploadValidator()
    {
        RuleFor(x => x.ItemId).NotEmpty();

        RuleFor(x => x.FileName)
            .NotEmpty().WithMessage("A file name is required.")
            // Path.GetFileName strips any directory a client tried to send.
            .Must(name => !string.IsNullOrWhiteSpace(Path.GetFileName(name)))
            .WithMessage("A file name is required.")
            .MaximumLength(300).WithMessage("File name must be 300 characters or fewer.");

        RuleFor(x => x.FileName)
            .Must(name => AllowedExtensions.Contains(Path.GetExtension(Path.GetFileName(name)).ToLowerInvariant()))
            .WithMessage($"Accepted image types: {string.Join(", ", AllowedExtensions)}.")
            .When(x => !string.IsNullOrWhiteSpace(Path.GetFileName(x.FileName)));

        RuleFor(x => x.SizeBytes)
            .GreaterThan(0).WithMessage("The image is empty.")
            .LessThanOrEqualTo(MaxBytes).WithMessage("Images must be 5 MB or smaller.");
    }
}

internal static class ServiceImageStore
{
    private const int MaxImagesPerService = 8;

    /// <summary>Checks the picture, stores its bytes and returns its row (not yet added to the database),
    /// appended after <paramref name="existing"/>: the first upload becomes the main picture.</summary>
    internal static async Task<ApiResult<TImage>> StoreAsync<TImage>(
        ServiceImageUpload request, Guid itemId, ICollection<TImage> existing, IFileStorage storage, DateTime now,
        CancellationToken cancellationToken)
        where TImage : IServiceImage, new()
    {
        if (existing.Count >= MaxImagesPerService)
            return ApiResult<TImage>.Failure($"A service can have at most {MaxImagesPerService} images.");

        var fileName = Path.GetFileName(request.FileName);
        var extension = Path.GetExtension(fileName).ToLowerInvariant();

        // Read the header before writing anything: a file whose bytes do not
        // match the extension it claims never reaches storage.
        var header = new byte[FileSignatures.HeaderLength];
        var read = await request.Content.ReadAtLeastAsync(
            header, header.Length, throwOnEndOfStream: false, cancellationToken);

        if (!FileSignatures.Matches(extension, header.AsSpan(0, read)))
            return ApiResult<TImage>.Failure($"That file is not a valid {extension} image.");

        if (!request.Content.CanSeek)
            return ApiResult<TImage>.Failure("The upload could not be read. Please try again.");
        request.Content.Seek(0, SeekOrigin.Begin);

        var imageId = Guid.CreateVersion7();
        var storageKey = $"maintenance-services/{itemId}/{imageId}{extension}";
        await storage.SaveAsync(request.Content, storageKey, cancellationToken);

        return ApiResult<TImage>.Success(new TImage
        {
            Id = imageId,
            CatalogueItemId = itemId,
            FileName = fileName,
            StorageKey = storageKey,
            ContentType = request.ContentType,
            SizeBytes = request.SizeBytes,
            SortOrder = existing.Count == 0 ? 0 : existing.Max(x => x.SortOrder) + 1,
            CreatedAt = now,
        });
    }
}

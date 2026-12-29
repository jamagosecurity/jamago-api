using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Application.Jobs;
using Jama.Domain.Entities;
using System.IO.Compression;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.MoiJobs;

/// <summary>
/// Files the MOI admin attaches to a job for the technician — the CCTV drawing, the BOQ, the storage calculation or
/// any other file — so the technician opens them on his phone at the site instead of collecting them from the office.
/// </summary>
internal static class MoiJobDocuments
{
    internal static readonly string[] Kinds = ["Drawing", "Boq", "Storage", "Other"];
    internal static readonly string[] Types = [".pdf", ".jpg", ".jpeg", ".png", ".webp", ".heic", ".xlsx", ".xls", ".docx", ".doc", ".dwg"];
    internal const long MaxBytes = 25 * 1024 * 1024;

    internal static int KindOrder(string kind) => Array.IndexOf(Kinds, kind) is var i and >= 0 ? i : Kinds.Length;

    internal static JobDocumentDto ToDto(MoiJobDocument d) =>
        new(d.Id, d.Kind, d.FileName, d.ContentType, d.Size, d.UploadedByName, d.CreatedAt);

    internal static string? NormaliseKind(string? kind) =>
        Kinds.FirstOrDefault(k => k.Equals((kind ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

    internal static string Label(string kind) => kind switch
    {
        "Drawing" => "CCTV drawing",
        "Boq" => "BOQ",
        "Storage" => "Storage calculation",
        _ => "File",
    };
}

public sealed record AddMoiJobDocumentCommand : IRequest<ApiResult<JobDocumentDto>>
{
    public Guid JobId { get; init; }
    public string? Kind { get; init; }
    public string? FileName { get; init; }
    public string? ContentType { get; init; }
    public long Size { get; init; }
    public Stream? Content { get; init; }
}

public sealed class AddMoiJobDocumentCommandHandler(
    IApplicationDbContext context, IFileStorage storage, ICurrentUser actor, TimeProvider clock)
    : IRequestHandler<AddMoiJobDocumentCommand, ApiResult<JobDocumentDto>>
{
    public async Task<ApiResult<JobDocumentDto>> Handle(AddMoiJobDocumentCommand r, CancellationToken ct)
    {
        static ApiResult<JobDocumentDto> Fail(string m) => ApiResult<JobDocumentDto>.Failure(m);

        // Files keep their own names; the kind is optional (the admin may upload many at once).
        var kind = MoiJobDocuments.NormaliseKind(r.Kind) ?? "Other";
        if (r.Content is null || r.Size <= 0) return Fail("Choose a file to upload.");
        if (r.Size > MoiJobDocuments.MaxBytes) return Fail("The file is too big. The limit is 25 MB.");

        var name = Path.GetFileName(r.FileName ?? "file").Trim();
        if (name.Length == 0) name = "file";
        if (name.Length > 200) name = name[^200..];
        var ext = Path.GetExtension(name).ToLowerInvariant();
        if (!MoiJobDocuments.Types.Contains(ext))
            return Fail("Upload a PDF, a photo (JPG, PNG, WEBP, HEIC), an Excel or Word file, or a DWG drawing.");

        var job = await context.MoiJobs.FirstOrDefaultAsync(x => x.Id == r.JobId, ct);
        if (job is null) return Fail("Job not found.");

        var header = new byte[FileSignatures.HeaderLength];
        var read = 0;
        while (read < header.Length)
        {
            var n = await r.Content.ReadAsync(header.AsMemory(read), ct);
            if (n == 0) break;
            read += n;
        }
        if (!FileSignatures.Matches(ext, header.AsSpan(0, read)))
            return Fail("This file does not open as the type its name says. Check it and try again.");

        Stream content;
        if (r.Content.CanSeek)
        {
            r.Content.Position = 0;
            content = r.Content;
        }
        else
        {
            var buffer = new MemoryStream();
            buffer.Write(header, 0, read);
            await r.Content.CopyToAsync(buffer, ct);
            buffer.Position = 0;
            content = buffer;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var doc = new MoiJobDocument
        {
            Id = Guid.CreateVersion7(),
            MoiJobId = job.Id,
            Kind = kind,
            FileName = name,
            ContentType = string.IsNullOrWhiteSpace(r.ContentType) ? "application/octet-stream" : r.ContentType.Trim()[..Math.Min(r.ContentType.Trim().Length, 120)],
            Size = r.Size,
            UploadedById = actor.UserId,
            UploadedByName = actor.DisplayName ?? "Admin",
            CreatedAt = now,
        };
        // Stored compressed to save space; opened normally again on download. If compressing does not make the file
        // smaller (photos and many PDFs are already compressed), the original is kept as it is.
        var original = new MemoryStream();
        await content.CopyToAsync(original, ct);
        var packed = new MemoryStream();
        await using (var gzip = new GZipStream(packed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            original.Position = 0;
            await original.CopyToAsync(gzip, ct);
        }
        doc.Compressed = packed.Length < original.Length;
        var toStore = doc.Compressed ? packed : original;
        toStore.Position = 0;
        doc.StorageKey = string.Join('/', "moi-documents", job.Id.ToString(), $"{doc.Id}{ext}{(doc.Compressed ? ".gz" : "")}");
        await storage.SaveAsync(toStore, doc.StorageKey, ct);

        context.MoiJobDocuments.Add(doc);
        context.MoiJobEvents.Add(new MoiJobEvent
        {
            JobId = job.Id, Action = "Document", ActorName = doc.UploadedByName,
            Note = $"File attached for the technician: {name}.",
            Revision = job.BillRevision, CreatedAt = now,
        });
        await context.SaveChangesAsync(ct);
        return ApiResult<JobDocumentDto>.Success(MoiJobDocuments.ToDto(doc));
    }
}

/// <summary>Removes an attached file (for example a drawing replaced by a newer one).</summary>
public sealed record DeleteMoiJobDocumentCommand(Guid DocumentId) : IRequest<ApiResult<bool>>;

public sealed class DeleteMoiJobDocumentCommandHandler(
    IApplicationDbContext context, IFileStorage storage, ICurrentUser actor, TimeProvider clock)
    : IRequestHandler<DeleteMoiJobDocumentCommand, ApiResult<bool>>
{
    public async Task<ApiResult<bool>> Handle(DeleteMoiJobDocumentCommand r, CancellationToken ct)
    {
        var doc = await context.MoiJobDocuments.Include(x => x.MoiJob).FirstOrDefaultAsync(x => x.Id == r.DocumentId, ct);
        if (doc is null) return ApiResult<bool>.Failure("File not found.");

        context.MoiJobDocuments.Remove(doc);
        context.MoiJobEvents.Add(new MoiJobEvent
        {
            JobId = doc.MoiJobId, Action = "DocumentRemoved", ActorName = actor.DisplayName ?? "Admin",
            Note = $"File removed: {doc.FileName}.",
            Revision = doc.MoiJob.BillRevision, CreatedAt = clock.GetUtcNow().UtcDateTime,
        });
        await context.SaveChangesAsync(ct);
        await storage.DeleteAsync(doc.StorageKey, ct);
        return ApiResult<bool>.Success(true);
    }
}

public sealed record MoiJobDocumentContent(Stream Content, string FileName, string ContentType);

/// <summary>Opens an attached file: for the MOI admins, and for the technician the job is assigned to.</summary>
public sealed record GetMoiJobDocumentQuery(Guid DocumentId) : IRequest<ApiResult<MoiJobDocumentContent>>;

public sealed class GetMoiJobDocumentQueryHandler(IApplicationDbContext context, IFileStorage storage, ICurrentUser actor)
    : IRequestHandler<GetMoiJobDocumentQuery, ApiResult<MoiJobDocumentContent>>
{
    public async Task<ApiResult<MoiJobDocumentContent>> Handle(GetMoiJobDocumentQuery r, CancellationToken ct)
    {
        static ApiResult<MoiJobDocumentContent> Fail(string m) => ApiResult<MoiJobDocumentContent>.Failure(m);

        var doc = await context.MoiJobDocuments.AsNoTracking().Include(x => x.MoiJob)
            .FirstOrDefaultAsync(x => x.Id == r.DocumentId, ct);
        if (doc is null) return Fail("File not found.");

        var allowed = actor.IsSuperAdmin
            || actor.Has(Permissions.MoiJobManage)
            || (doc.MoiJob.AssignedToId == actor.UserId && actor.Has(Permissions.MoiJobWork));
        if (!allowed) return Fail("File not found.");

        var stream = await storage.OpenReadAsync(doc.StorageKey, ct);
        if (stream is null) return Fail("The file is missing.");
        Stream content = doc.Compressed ? new GZipStream(stream, CompressionMode.Decompress) : stream;
        return ApiResult<MoiJobDocumentContent>.Success(new(content, doc.FileName, doc.ContentType));
    }
}

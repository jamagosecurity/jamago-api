using Jama.Application.Common;
using Jama.Application.Common.Models;
using Jama.Application.SiteVisits;
using Jama.Web.Infrastructure;
using MediatR;

namespace Jama.Web.Endpoints;

public sealed record SiteVisitAreaBody(string? Name, int? SortOrder);

public sealed record SiteVisitTranscriptBody(string? Transcript);
public sealed record SiteVisitPhotoFrameBody(int Rotation, double Zoom, double FocusX, double FocusY);

/// <summary>
/// Staff and technicians can browse site visit reports and media. PDF exports require the management grant.
/// </summary>
public sealed class SiteVisits : EndpointGroupBase
{
    public override void Map(WebApplication app)
    {
        const string access = AuthorizationPolicies.SiteVisitAccess;
        app.MapGroup(this)
            .MapGet(List, permission: AuthorizationPolicies.SiteVisitRead)
            .MapGet(Get, "{id:guid}", permission: AuthorizationPolicies.SiteVisitRead)
            .MapPost(Create, permission: access)
            .MapPut(Update, "{id:guid}", permission: access)
            .MapPost(Submit, "{id:guid}/submit", permission: access)
            .MapPost(Reopen, "{id:guid}/reopen", permission: Permissions.SiteVisitManage)
            .MapDelete(Delete, "{id:guid}", permission: access)
            .MapPost(AddArea, "{id:guid}/areas", permission: access)
            .MapPut(UpdateArea, "{id:guid}/areas/{areaId:guid}", permission: access)
            .MapDelete(DeleteArea, "{id:guid}/areas/{areaId:guid}", permission: access)
            .MapPost(AddItem, "{id:guid}/items", permission: access)
            .MapPut(UpdateItem, "{id:guid}/items/{itemId:guid}", permission: access)
            .MapPut(ReorderItems, "{id:guid}/items/order", permission: access)
            .MapDelete(DeleteItem, "{id:guid}/items/{itemId:guid}", permission: access)
            .MapPost(Upload, "{id:guid}/media", permission: access, allowFileUpload: true)
            .MapGet(OpenMedia, "media/{mediaId:guid}", permission: AuthorizationPolicies.SiteVisitRead)
            .MapPut(UpdateMedia, "media/{mediaId:guid}", permission: access)
            .MapPost(Transcribe, "media/{mediaId:guid}/transcribe", permission: access)
            .MapPut(SetFrame, "media/{mediaId:guid}/frame", permission: access)
            .MapDelete(DeleteMedia, "media/{mediaId:guid}", permission: access)
            .MapGet(Pdf, "{id:guid}/pdf", permission: AuthorizationPolicies.SiteVisitRead);
    }

    private static IResult Reply<T>(ApiResult<T> r) => r.Succeeded ? Results.Ok(r) : Results.BadRequest(r);

    public async Task<IResult> List(ISender s, string? search, string? status, bool? mine, string? kind, CancellationToken ct) =>
        Reply(await s.Send(new GetSiteVisitsQuery(search, status, mine ?? false, kind), ct));

    public async Task<IResult> Get(ISender s, Guid id, CancellationToken ct)
    {
        var r = await s.Send(new GetSiteVisitQuery(id), ct);
        return r.Succeeded ? Results.Ok(r) : Results.NotFound(r);
    }

    public async Task<IResult> Create(ISender s, CreateSiteVisitCommand c, CancellationToken ct) => Reply(await s.Send(c, ct));

    public async Task<IResult> Update(ISender s, Guid id, UpdateSiteVisitCommand c, CancellationToken ct) => Reply(await s.Send(c with { Id = id }, ct));

    public async Task<IResult> Submit(ISender s, Guid id, CancellationToken ct) => Reply(await s.Send(new SetSiteVisitStatusCommand(id, true), ct));

    public async Task<IResult> Reopen(ISender s, Guid id, CancellationToken ct) => Reply(await s.Send(new SetSiteVisitStatusCommand(id, false), ct));

    public async Task<IResult> Delete(ISender s, Guid id, CancellationToken ct) => Reply(await s.Send(new DeleteSiteVisitCommand(id), ct));

    public async Task<IResult> AddArea(ISender s, Guid id, SiteVisitAreaBody b, CancellationToken ct) =>
        Reply(await s.Send(new SaveSiteVisitAreaCommand(id, null, b.Name, b.SortOrder), ct));

    public async Task<IResult> UpdateArea(ISender s, Guid id, Guid areaId, SiteVisitAreaBody b, CancellationToken ct) =>
        Reply(await s.Send(new SaveSiteVisitAreaCommand(id, areaId, b.Name, b.SortOrder), ct));

    public async Task<IResult> DeleteArea(ISender s, Guid id, Guid areaId, CancellationToken ct) =>
        Reply(await s.Send(new DeleteSiteVisitAreaCommand(id, areaId), ct));

    public async Task<IResult> AddItem(ISender s, Guid id, SaveSiteVisitItemCommand c, CancellationToken ct) =>
        Reply(await s.Send(c with { VisitId = id, ItemId = null }, ct));

    public async Task<IResult> UpdateItem(ISender s, Guid id, Guid itemId, SaveSiteVisitItemCommand c, CancellationToken ct) =>
        Reply(await s.Send(c with { VisitId = id, ItemId = itemId }, ct));

    public async Task<IResult> ReorderItems(ISender s, Guid id, ReorderSiteVisitItemsCommand c, CancellationToken ct) =>
        Reply(await s.Send(c with { VisitId = id }, ct));

    public async Task<IResult> DeleteItem(ISender s, Guid id, Guid itemId, CancellationToken ct) =>
        Reply(await s.Send(new DeleteSiteVisitItemCommand(id, itemId), ct));

    public async Task<IResult> Upload(ISender s, Guid id, HttpRequest request, CancellationToken ct)
    {
        if (!request.HasFormContentType) return Results.BadRequest(ApiResult<bool>.Failure("Send the file as a form upload."));
        var form = await request.ReadFormAsync(ct);
        var file = form.Files.GetFile("file");
        if (file is null || file.Length == 0) return Results.BadRequest(ApiResult<bool>.Failure("Choose a file."));
        await using var stream = file.OpenReadStream();
        return Reply(await s.Send(new UploadSiteVisitMediaCommand
        {
            VisitId = id,
            ItemId = Guid.TryParse(form["itemId"], out var itemId) ? itemId : null,
            Kind = form["kind"].ToString(),
            Role = form["role"].ToString(),
            DurationSeconds = int.TryParse(form["duration"], out var seconds) ? seconds : null,
            Transcript = form["transcript"].ToString(),
            FileName = file.FileName,
            ContentType = file.ContentType,
            Size = file.Length,
            Content = stream,
        }, ct));
    }

    public async Task<IResult> OpenMedia(ISender s, Guid mediaId, CancellationToken ct)
    {
        var r = await s.Send(new GetSiteVisitMediaQuery(mediaId), ct);
        return r.Succeeded
            ? Results.File(r.Data!.Content, r.Data.ContentType, enableRangeProcessing: true)
            : Results.NotFound(r);
    }

    public async Task<IResult> UpdateMedia(ISender s, Guid mediaId, SiteVisitTranscriptBody b, CancellationToken ct) =>
        Reply(await s.Send(new UpdateSiteVisitMediaCommand(mediaId, b.Transcript), ct));

    public async Task<IResult> SetFrame(ISender s, Guid mediaId, SiteVisitPhotoFrameBody b, CancellationToken ct) =>
        Reply(await s.Send(new SetSiteVisitPhotoFrameCommand(mediaId, b.Rotation, b.Zoom, b.FocusX, b.FocusY), ct));

    public async Task<IResult> Transcribe(ISender s, Guid mediaId, CancellationToken ct) =>
        Reply(await s.Send(new TranscribeSiteVisitMediaCommand(mediaId), ct));

    public async Task<IResult> DeleteMedia(ISender s, Guid mediaId, CancellationToken ct) =>
        Reply(await s.Send(new DeleteSiteVisitMediaCommand(mediaId), ct));

    /// <summary>The report PDF; <c>?client=true</c> gives the clean copy for the client (no staff notes).</summary>
    public async Task<IResult> Pdf(ISender s, Guid id, bool? client, CancellationToken ct)
    {
        var r = await s.Send(new GetSiteVisitPdfQuery(id, client == true), ct);
        return r.Succeeded ? Results.File(r.Data!.Content, r.Data.ContentType, r.Data.FileName) : Results.NotFound(r);
    }
}

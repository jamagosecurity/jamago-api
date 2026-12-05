using Jama.Application.Boqs.Commands.ApproveBoq;
using Jama.Application.Boqs.Commands.CreateBoqContract;
using Jama.Application.Boqs.Commands.CreateBoq;
using Jama.Application.Boqs.Commands.DeleteBoq;
using Jama.Application.Boqs.Commands.DuplicateBoq;
using Jama.Application.Boqs.Commands.RejectBoq;
using Jama.Application.Boqs.Commands.SeenBoqNotifications;
using Jama.Application.Boqs.Commands.SubmitBoq;
using Jama.Application.Boqs.Commands.UpdateBoq;
using Jama.Application.Boqs.Commands.UpdateBoqContractText;
using Jama.Application.Boqs.Queries.GetBoq;
using Jama.Application.Boqs.Queries.GetBoqFlow;
using Jama.Application.Boqs.Queries.GetBoqPdf;
using Jama.Application.Boqs.Queries.GetBoqNotifications;
using Jama.Application.Boqs.Queries.GetBoqs;
using Jama.Application.Boqs.Queries.GetContractPdf;
using Jama.Application.Boqs.Queries.GetDefaultContractText;
using Jama.Application.Boqs.Queries.GetDefaultTerms;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Web.Infrastructure;
using MediatR;

namespace Jama.Web.Endpoints;

/// <summary>
/// Bills of quantities, assembled from the stock catalogue.
///
/// Two grants, on purpose. boq.manage builds a quotation and submits it;
/// boq.approve answers it. Reads accept either, because an approver has to open
/// the document to decide on it — see AuthorizationPolicies.BoqRead. Admins hold
/// both implicitly, and can grant each to individual staff.
///
/// The split is enforced here rather than by which buttons the client draws: a
/// request straight to /approve from an account without the grant is refused by
/// the policy, whatever the screen it came from was showing.
///
/// Rates are not part of the contract. A line names a stock item and a quantity;
/// the server reads the price from the catalogue. Staff choose what and how
/// many, an administrator decides what it costs, and no request can cross that
/// line — see BoqWriter.
/// </summary>
public sealed class Boqs : EndpointGroupBase
{
    public override void Map(WebApplication app)
    {
        app.MapGroup(this)
            // Holders of the Non-MOI & Villa grant alone stay in that panel — see QuoteBookFilters.
            .AddEndpointFilter(QuoteBookFilters.Quotations)
            .MapGet(GetAll, permission: AuthorizationPolicies.BoqRead)
            // Anyone who may see a quotation may be told about decisions on it.
            // WHICH decisions is the query's business, not the policy's: an
            // administrator is told about everything, everybody else about their
            // own work and their own decisions. Route constraints keep these
            // clear of "{id:guid}".
            .MapGet(GetNotifications, "notifications", permission: AuthorizationPolicies.BoqRead)
            .MapPost(SeenNotifications, "notifications/seen", permission: AuthorizationPolicies.BoqRead)
            .MapGet(GetDefaultTerms, "default-terms", permission: AuthorizationPolicies.BoqBuild)
            .MapGet(GetPdf, "{id:guid}/pdf", permission: AuthorizationPolicies.BoqRead)
            // The same download as PDF, Excel or Word: ?format=pdf (default), excel or word.
            .MapGet(GetPdf, "{id:guid}/file", permission: AuthorizationPolicies.BoqRead)
            // Every office account may open a created contract (the handler holds back one not created yet).
            .MapGet(GetContractPdf, "{id:guid}/contract", permission: AuthorizationPolicies.ContractRead)
            // "Create contract": fixes the wording and records who made it.
            .MapPost(CreateContract, "{id:guid}/contract", permission: AuthorizationPolicies.BoqRead)
            // Preview: the wording on screen printed as a PDF, saving nothing.
            .MapPost(PreviewContract, "{id:guid}/contract/preview", permission: AuthorizationPolicies.BoqRead)
            .MapGet(GetDefaultContractText, "{id:guid}/default-contract-text", permission: AuthorizationPolicies.BoqRead)
            .MapPut(UpdateContractText, "{id:guid}/contract-text", permission: AuthorizationPolicies.BoqBuild)
            // The document chain shown across the top of a quotation: quotation → proforma → contract.
            .MapGet(GetFlow, "{id:guid}/flow", permission: AuthorizationPolicies.BoqRead)
            .MapGet(GetById, "{id:guid}", permission: AuthorizationPolicies.BoqRead)
            .MapPost(Create, permission: AuthorizationPolicies.BoqBuild)
            .MapPut(Update, "{id:guid}", permission: AuthorizationPolicies.BoqBuild)
            // Submitting is the last step of building, so it goes with building.
            .MapPost(Submit, "{id:guid}/submit", permission: AuthorizationPolicies.BoqBuild)
            .MapPost(Duplicate, "{id:guid}/duplicate", permission: AuthorizationPolicies.BoqBuild)
            // Answering it does not.
            .MapPost(Approve, "{id:guid}/approve", permission: Permissions.BoqApprove)
            .MapPost(Reject, "{id:guid}/reject", permission: Permissions.BoqApprove)
            .MapDelete(Delete, "{id:guid}", permission: AuthorizationPolicies.BoqBuild);
    }

    public async Task<IResult> GetAll(
        ISender sender,
        [AsParameters] GetBoqsQuery query,
        CancellationToken cancellationToken) =>
        Results.Ok(await sender.Send(query, cancellationToken));

    public async Task<IResult> GetById(ISender sender, Guid id, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetBoqQuery(id), cancellationToken);
        return result.Succeeded ? Results.Ok(result) : Results.NotFound(result);
    }

    public async Task<IResult> GetDefaultTerms(ISender sender, CancellationToken cancellationToken) =>
        Results.Ok(await sender.Send(new GetDefaultTermsQuery(), cancellationToken));

    public async Task<IResult> Create(
        ISender sender,
        CreateBoqCommand command,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(command, cancellationToken);
        return result.Succeeded
            ? Results.Created($"/api/boqs/{result.Data!.Id}", result)
            : Results.BadRequest(result);
    }

    public async Task<IResult> Duplicate(ISender sender, Guid id, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new DuplicateBoqCommand(id), cancellationToken);
        return result.Succeeded
            ? Results.Created($"/api/boqs/{result.Data!.Id}", result)
            : Results.NotFound(result);
    }

    public async Task<IResult> Update(
        ISender sender,
        Guid id,
        UpdateBoqCommand command,
        CancellationToken cancellationToken)
    {
        // The route id wins over anything in the body, so a caller cannot address
        // one BOQ and rewrite another.
        var result = await sender.Send(command with { Id = id }, cancellationToken);
        return result.Succeeded ? Results.Ok(result) : Results.BadRequest(result);
    }

    public async Task<IResult> GetNotifications(
        ISender sender,
        [AsParameters] GetBoqNotificationsQuery query,
        CancellationToken cancellationToken) =>
        Results.Ok(await sender.Send(query, cancellationToken));

    public async Task<IResult> SeenNotifications(ISender sender, CancellationToken cancellationToken) =>
        Results.Ok(await sender.Send(new SeenBoqNotificationsCommand(), cancellationToken));

    public async Task<IResult> Submit(ISender sender, Guid id, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new SubmitBoqCommand(id), cancellationToken);
        return result.Succeeded ? Results.Ok(result) : Results.BadRequest(result);
    }

    public async Task<IResult> Approve(
        ISender sender,
        Guid id,
        ApproveBoqCommand command,
        CancellationToken cancellationToken)
    {
        // The route id wins over the body, as it does on reject and update.
        var result = await sender.Send(command with { Id = id }, cancellationToken);
        return result.Succeeded ? Results.Ok(result) : Results.BadRequest(result);
    }

    public async Task<IResult> Reject(
        ISender sender,
        Guid id,
        RejectBoqCommand command,
        CancellationToken cancellationToken)
    {
        // The route id wins over the body, as it does on update.
        var result = await sender.Send(command with { Id = id }, cancellationToken);
        return result.Succeeded ? Results.Ok(result) : Results.BadRequest(result);
    }

    public async Task<IResult> Delete(ISender sender, Guid id, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new DeleteBoqCommand(id), cancellationToken);
        return result.Succeeded ? Results.Ok(result) : Results.NotFound(result);
    }

    public async Task<IResult> GetPdf(
        ISender sender, Guid id, bool? includeTermsPage, string? termsLanguage, string? format,
        CancellationToken cancellationToken)
    {
        if (ExportFormats.Parse(format) is not { } chosen)
            return Results.BadRequest(ApiResult<string>.Failure("Choose PDF, Excel or Word."));

        // Missing query param means "not specified", not "false" — the default
        // stays ON, same as before this option existed.
        var language = Enum.TryParse<BoqTermsLanguage>(termsLanguage, ignoreCase: true, out var parsed)
            ? parsed
            : BoqTermsLanguage.English;

        var result = await sender.Send(
            new GetBoqPdfQuery(id, includeTermsPage ?? true, language, chosen), cancellationToken);
        if (!result.Succeeded || result.Data is null)
            return Results.NotFound(ApiResult<string>.Failure(result.Errors));

        return Results.File(result.Data.Content, result.Data.ContentType, result.Data.FileName);
    }

    public async Task<IResult> GetContractPdf(ISender sender, Guid id, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetContractPdfQuery(id), cancellationToken);
        if (!result.Succeeded || result.Data is null)
            return Results.NotFound(ApiResult<string>.Failure(result.Errors));

        return Results.File(result.Data.Content, "application/pdf", result.Data.FileName);
    }

    public async Task<IResult> GetFlow(ISender sender, Guid id, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetBoqFlowQuery(id), cancellationToken);
        return result.Succeeded ? Results.Ok(result) : Results.NotFound(result);
    }

    public async Task<IResult> PreviewContract(
        ISender sender, Guid id, UpdateContractTextRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetContractPdfQuery(id, request.ContractText ?? string.Empty), cancellationToken);
        if (!result.Succeeded || result.Data is null)
            return Results.BadRequest(ApiResult<string>.Failure(result.Errors));

        return Results.File(result.Data.Content, "application/pdf");
    }

    public async Task<IResult> CreateContract(ISender sender, Guid id, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new CreateBoqContractCommand(id), cancellationToken);
        return result.Succeeded ? Results.Ok(result) : Results.BadRequest(result);
    }

    public async Task<IResult> GetDefaultContractText(ISender sender, Guid id, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetDefaultContractTextQuery(id), cancellationToken);
        return result.Succeeded ? Results.Ok(result) : Results.BadRequest(result);
    }

    public async Task<IResult> UpdateContractText(
        ISender sender,
        Guid id,
        UpdateContractTextRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new UpdateBoqContractTextCommand(id, request.ContractText), cancellationToken);
        return result.Succeeded ? Results.Ok(result) : Results.BadRequest(result);
    }
}

public sealed record UpdateContractTextRequest(string? ContractText);

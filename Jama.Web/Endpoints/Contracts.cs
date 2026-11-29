using Jama.Application.Boqs.Queries.GetContracts;
using Jama.Application.Common;
using Jama.Application.Common.Models;
using Jama.Web.Infrastructure;
using MediatR;

namespace Jama.Web.Endpoints;

/// <summary>
/// The contract register, open to every office account: each approved quotation, whether its contract is done,
/// who created it and who changed it, and its full history. Creating and editing go through /api/boqs.
/// </summary>
public sealed class Contracts : EndpointGroupBase
{
    public override void Map(WebApplication app)
    {
        app.MapGroup(this)
            .MapGet(GetAll, permission: AuthorizationPolicies.ContractRead)
            .MapGet(GetOne, "{boqId:guid}", permission: AuthorizationPolicies.ContractRead);
    }

    private static IResult Reply<T>(ApiResult<T> result) => result.Succeeded ? Results.Ok(result) : Results.BadRequest(result);

    public async Task<IResult> GetAll(ISender sender, CancellationToken ct) =>
        Reply(await sender.Send(new GetContractsQuery(), ct));

    public async Task<IResult> GetOne(ISender sender, Guid boqId, CancellationToken ct)
    {
        var result = await sender.Send(new GetContractQuery(boqId), ct);
        return result.Succeeded ? Results.Ok(result) : Results.NotFound(result);
    }
}

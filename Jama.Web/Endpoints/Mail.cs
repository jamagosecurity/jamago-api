using Jama.Application.Common;
using Jama.Application.Mail.Commands;
using Jama.Application.Mail.Queries;
using Jama.Web.Infrastructure;
using MediatR;

namespace Jama.Web.Endpoints;

/// <summary>Company mail. Administrators and mail.read holders read every mailbox; other staff use the mailbox set on
/// their profile. Who may read, send and delete where is checked in the handlers (MailAccess).</summary>
public sealed class Mail : EndpointGroupBase
{
    public override void Map(WebApplication app)
    {
        app.MapGroup(this)
            .MapGet(GetMessages, "messages", permission: AuthorizationPolicies.MailAccess)
            .MapGet(GetMessage, "messages/{id:guid}", permission: AuthorizationPolicies.MailAccess)
            .MapGet(GetAccounts, "accounts", permission: AuthorizationPolicies.MailAccess)
            .MapPost(SetRead, "messages/{id:guid}/read", permission: AuthorizationPolicies.MailAccess)
            .MapPost(Send, "send", permission: AuthorizationPolicies.MailAccess)
            .MapPost(Delete, "messages/delete", permission: AuthorizationPolicies.MailAccess);
    }

    public async Task<IResult> GetMessages(ISender sender, CancellationToken ct,
        string? account = null, string? folder = null, string? search = null, int page = 1, int pageSize = 50, bool unread = false) =>
        Results.Ok(await sender.Send(new GetMailMessagesQuery(account, folder, search, page, pageSize, unread), ct));

    public sealed record SetReadBody(bool Read);

    public sealed record DeleteBody(IReadOnlyList<Guid>? Ids);

    public async Task<IResult> Delete(ISender sender, DeleteBody body, CancellationToken ct)
    {
        var r = await sender.Send(new DeleteMailCommand(body.Ids ?? []), ct);
        return r.Succeeded ? Results.Ok(r) : Results.BadRequest(r);
    }

    public async Task<IResult> SetRead(ISender sender, Guid id, SetReadBody body, CancellationToken ct)
    {
        var r = await sender.Send(new SetMailReadCommand(id, body.Read), ct);
        return r.Succeeded ? Results.Ok(r) : Results.NotFound(r);
    }

    public async Task<IResult> GetMessage(ISender sender, Guid id, CancellationToken ct)
    {
        var r = await sender.Send(new GetMailMessageQuery(id), ct);
        return r.Succeeded ? Results.Ok(r) : Results.NotFound(r);
    }

    public async Task<IResult> Send(ISender sender, SendMailCommand command, CancellationToken ct)
    {
        var result = await sender.Send(command, ct);
        return result.Succeeded ? Results.Ok(result) : Results.BadRequest(result);
    }

    public async Task<IResult> GetAccounts(ISender sender, CancellationToken ct) =>
        Results.Ok(await sender.Send(new GetMailAccountsQuery(), ct));
}

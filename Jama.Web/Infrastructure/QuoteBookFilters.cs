using System.Security.Claims;
using Jama.Application.Boqs.Commands.CreateBoq;
using Jama.Application.Boqs.Queries.GetBoqs;
using Jama.Application.Cameras.Commands.CreateCamera;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace Jama.Web.Infrastructure;

/// <summary>
/// Keeps an account that holds only the Non-MOI &amp; Villa grants (projectboq.manage, projectinventory.manage) inside
/// that panel.
///
/// The quotation and stock routes are shared by both panels, so the route policy (BoqRead, BoqBuild, InventoryEdit)
/// can only say "this account may use the screens at all". Which panel a request touches is only known from the
/// quotation or item it names, so it is checked here, once, for every route in the group — rather than in each
/// handler, where one forgotten check would open the MOI side.
///
/// Accounts holding the MOI-wide grants (boq.manage, boq.approve, boq.viewAll, camera.manage) and administrators
/// pass straight through: nothing changes for anyone who had access before these grants existed.
/// </summary>
public static class QuoteBookFilters
{
    /// <summary>For the /api/boqs group.</summary>
    public static async ValueTask<object?> Quotations(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var user = http.User;
        var policies = PoliciesOf(http);

        bool bothPanels;
        if (policies.Contains(AuthorizationPolicies.BoqBuild))
            bothPanels = Has(user, Permissions.BoqManage);
        else if (policies.Contains(AuthorizationPolicies.BoqRead))
            bothPanels = Has(user, Permissions.BoqManage) || Has(user, Permissions.BoqApprove) || Has(user, Permissions.BoqViewAll);
        else
            return await next(context); // approve/reject and the contract register: not opened by the projects grant

        if (bothPanels || user.IsInRole(Roles.Admin))
            return await next(context);

        // From here the account reached the route through projectboq.manage alone.
        foreach (var argument in context.Arguments)
        {
            if (argument is CreateBoqCommand create && !QuoteBooks.IsProjects(create.Kind))
                return Results.Forbid();
            if (argument is GetBoqsQuery list && list.Projects != true)
                return Results.Forbid();
        }

        if (RouteGuid(http, "id") is { } id)
        {
            var db = http.RequestServices.GetRequiredService<IApplicationDbContext>();
            var kind = await db.Boqs.AsNoTracking().Where(b => b.Id == id).Select(b => (BoqKind?)b.Kind)
                .FirstOrDefaultAsync(http.RequestAborted);
            if (kind is null || !QuoteBooks.IsProjects(kind.Value))
                return Results.NotFound();
        }

        return await next(context);
    }

    /// <summary>For the /api/cameras group: writes only (reads are open to every signed-in account).</summary>
    public static async ValueTask<object?> Inventory(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var user = http.User;

        if (!PoliciesOf(http).Contains(AuthorizationPolicies.InventoryEdit)
            || user.IsInRole(Roles.Admin)
            || Has(user, Permissions.CameraManage))
            return await next(context);

        // From here the account reached the route through projectinventory.manage alone.
        foreach (var argument in context.Arguments)
        {
            if (argument is CreateCameraCommand create && create.Catalogue != InventoryCatalogue.Projects)
                return Results.Forbid();
        }

        var db = http.RequestServices.GetRequiredService<IApplicationDbContext>();
        InventoryCatalogue? catalogue = null;
        if (RouteGuid(http, "id") is { } id)
        {
            catalogue = await db.Cameras.AsNoTracking().Where(c => c.Id == id).Select(c => (InventoryCatalogue?)c.Catalogue)
                .FirstOrDefaultAsync(http.RequestAborted);
            if (catalogue != InventoryCatalogue.Projects)
                return Results.NotFound();
        }
        else if (RouteGuid(http, "imageId") is { } imageId)
        {
            catalogue = await db.CameraImages.AsNoTracking().Where(i => i.Id == imageId)
                .Select(i => (InventoryCatalogue?)db.Cameras.Where(c => c.Id == i.CameraId).Select(c => c.Catalogue).FirstOrDefault())
                .FirstOrDefaultAsync(http.RequestAborted);
            if (catalogue != InventoryCatalogue.Projects)
                return Results.NotFound();
        }

        return await next(context);
    }

    private static HashSet<string> PoliciesOf(HttpContext http) =>
        http.GetEndpoint()?.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Select(a => a.Policy).OfType<string>().ToHashSet() ?? [];

    private static bool Has(ClaimsPrincipal user, string permission) => user.HasClaim(PermissionClaims.Type, permission);

    private static Guid? RouteGuid(HttpContext http, string name) =>
        http.Request.RouteValues.TryGetValue(name, out var raw) && Guid.TryParse(raw?.ToString(), out var value)
            ? value
            : null;
}

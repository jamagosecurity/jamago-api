using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Jama.Application.Common;
using Jama.Application.Options;
using Microsoft.AspNetCore.Authorization;

namespace Jama.Web.Infrastructure;

/// <summary>
/// Registers one authorization policy per permission, named after the permission
/// key itself. Endpoints opt in with <c>RequirePermission(Permissions.DiaUpload)</c>,
/// which keeps authorization declarative instead of scattering claim checks
/// through handlers.
///
/// The Admin role satisfies every policy on its own, without needing the matching
/// claim. Admins are already granted all permissions when a token is minted, so
/// this changes nothing about who may do what — but it means a token issued
/// before a permission existed, or before permission claims shipped at all, does
/// not lock an administrator out of their own console until they re-authenticate.
/// An endpoint moving from role-gated to permission-gated is otherwise a silent
/// breaking change for every session already in flight.
/// </summary>
public static class PermissionPolicies
{
    public static AuthorizationBuilder AddPermissionPolicies(this AuthorizationBuilder builder)
    {
        foreach (var permission in Permissions.All)
        {
            var key = permission.Key;
            builder.AddPolicy(key, policy => policy
                .RequireAuthenticatedUser()
                .RequireAssertion(context =>
                    context.User.IsInRole(Roles.Admin)
                    || context.User.HasClaim(PermissionClaims.Type, key)));
        }

        // Composite: either grant opens a quotation. Registered here rather than
        // in the loop above because it is not a permission anybody is granted —
        // it is the question "may this person look at one at all".
        builder.AddPolicy(AuthorizationPolicies.BoqRead, policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context =>
                context.User.IsInRole(Roles.Admin)
                || context.User.HasClaim(PermissionClaims.Type, Permissions.BoqManage)
                || context.User.HasClaim(PermissionClaims.Type, Permissions.BoqApprove)
                || context.User.HasClaim(PermissionClaims.Type, Permissions.ProjectBoqManage)));

        // Building a quotation, in either panel or the Non-MOI & Villa one only (narrowed by QuoteBookFilters).
        builder.AddPolicy(AuthorizationPolicies.BoqBuild, policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context =>
                context.User.IsInRole(Roles.Admin)
                || context.User.HasClaim(PermissionClaims.Type, Permissions.BoqManage)
                || context.User.HasClaim(PermissionClaims.Type, Permissions.ProjectBoqManage)));

        // Changing stock items, in either inventory or the Non-MOI & Villa one only (narrowed by QuoteBookFilters).
        builder.AddPolicy(AuthorizationPolicies.InventoryEdit, policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context =>
                context.User.IsInRole(Roles.Admin)
                || context.User.HasClaim(PermissionClaims.Type, Permissions.CameraManage)
                || context.User.HasClaim(PermissionClaims.Type, Permissions.ProjectInventoryManage)));

        builder.AddPolicy(AuthorizationPolicies.MailAccess, policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context =>
                context.User.IsInRole(Roles.Admin) || context.User.IsInRole(Roles.Staff)));

        // Every office account reads the contract register and opens created contracts.
        builder.AddPolicy(AuthorizationPolicies.ContractRead, policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context =>
                context.User.IsInRole(Roles.Admin) || context.User.IsInRole(Roles.Staff)));

        static bool CanWorkOnSiteVisits(ClaimsPrincipal user) =>
            user.IsInRole(Roles.Admin) || user.IsInRole(Roles.Technician)
            || user.HasClaim(PermissionClaims.Type, Permissions.SiteVisitWork)
            || user.HasClaim(PermissionClaims.Type, Permissions.SiteVisitManage);

        builder.AddPolicy(AuthorizationPolicies.SiteVisitRead, policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context => context.User.IsInRole(Roles.Staff) || CanWorkOnSiteVisits(context.User)));
        // Every staff member may start and fill in their own site visits (2026-12-21).
        builder.AddPolicy(AuthorizationPolicies.SiteVisitAccess, policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context => context.User.IsInRole(Roles.Staff) || CanWorkOnSiteVisits(context.User)));

        // Same shape, for drawings: either grant is enough to open one.
        builder.AddPolicy(AuthorizationPolicies.DrawingRead, policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context =>
                context.User.IsInRole(Roles.Admin)
                || context.User.HasClaim(PermissionClaims.Type, Permissions.DrawingManage)
                || context.User.HasClaim(PermissionClaims.Type, Permissions.DrawingApprove)));

        // The Non-MOI inventory is kept up to date by the office and the technicians alike.
        builder.AddPolicy(AuthorizationPolicies.NonMoiCatalogueEdit, policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context =>
                context.User.IsInRole(Roles.Admin)
                || context.User.HasClaim(PermissionClaims.Type, Permissions.NonMoiJobManage)
                || context.User.HasClaim(PermissionClaims.Type, Permissions.NonMoiJobWork)));

        return builder;
    }

    /// <summary>
    /// Registers <see cref="AuthorizationPolicies.SuperAdmin"/>, satisfied only by
    /// the seeded root account. The email claim is compared against AdminSeed:Email
    /// — the same value the seeder uses — so the super administrator is whoever the
    /// deployment says it is, with no extra column to keep in step.
    ///
    /// Fails closed: if AdminSeed:Email is missing the assertion denies everyone,
    /// rather than degrading to "any Admin" and quietly widening a destructive
    /// action on a misconfigured deployment.
    /// </summary>
    public static AuthorizationBuilder AddSuperAdminPolicy(
        this AuthorizationBuilder builder,
        IConfiguration configuration)
    {
        var seed = configuration
            .GetSection(AdminSeedSettings.SectionName)
            .Get<AdminSeedSettings>() ?? new AdminSeedSettings();

        builder.AddPolicy(AuthorizationPolicies.SuperAdmin, policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context =>
            {
                if (!context.User.IsInRole(Roles.Admin))
                {
                    return false;
                }

                var email = context.User.FindFirstValue(JwtRegisteredClaimNames.Email)
                    ?? context.User.FindFirstValue(ClaimTypes.Email);

                return seed.IsSuperAdmin(email);
            }));

        return builder;
    }
}

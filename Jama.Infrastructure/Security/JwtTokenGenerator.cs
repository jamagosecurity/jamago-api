using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Jama.Application.Auth;
using Jama.Application.Common;
using Jama.Application.Options;
using Jama.Domain.Entities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Jama.Infrastructure.Security;

public class JwtTokenGenerator(
    IOptions<JwtSettings> options,
    IOptions<AdminSeedSettings> adminSeed) : ITokenGenerator
{
    public LoginResponse Generate(AdminUser user)
    {
        var settings = options.Value;
        var expiresAtUtc = DateTime.UtcNow.AddMinutes(
            user.Role == Roles.Technician ? Math.Max(settings.AccessTokenMinutes, settings.TechnicianTokenMinutes) : settings.AccessTokenMinutes);
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.Key));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Role, user.Role),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
        };

        // Callers must have re-authenticated for permission changes to take
        // effect, which is why tokens are short-lived.
        var granted = Permissions.EffectiveFor(
            user.Role,
            user.Permissions.Select(p => p.Permission));

        claims.AddRange(granted.Select(p => new Claim(PermissionClaims.Type, p)));

        var token = new JwtSecurityToken(
            issuer: settings.Issuer,
            audience: settings.Audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: expiresAtUtc,
            signingCredentials: credentials);

        var accessToken = new JwtSecurityTokenHandler().WriteToken(token);

        return new LoginResponse(
            accessToken,
            expiresAtUtc,
            new UserSummaryDto(
                user.Id,
                user.Email,
                user.FullName,
                user.Role,
                granted,
                adminSeed.Value.IsSuperAdmin(user.Email),
                user.Designation,
                Jama.Application.Profiles.ProfileRules.PhotoVersion(user),
                user.Phone,
                Jama.Application.Mail.MailAccess.Split(user.MailboxKeys)));
    }
}

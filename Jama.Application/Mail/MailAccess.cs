using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Mail;

/// <summary>
/// Who reaches which company mailbox. Administrators (the super admin included) and mail.read holders see every
/// mailbox; any other staff member reaches only the mailbox set as theirs on their profile.
/// </summary>
public static class MailAccess
{
    public static bool SeesAll(ICurrentUser user) =>
        user.Role == Roles.Admin || user.IsSuperAdmin || user.Has(Permissions.MailRead);

    /// <summary>Sending and deleting in any mailbox: administrators only.</summary>
    public static bool ManagesAll(ICurrentUser user) => user.Role == Roles.Admin || user.IsSuperAdmin;

    public static Task<string?> OwnMailboxAsync(IApplicationDbContext context, ICurrentUser user, CancellationToken ct) =>
        context.AdminUsers.AsNoTracking().Where(u => u.Id == user.UserId).Select(u => u.MailboxKey).FirstOrDefaultAsync(ct);

    /// <summary>The mailbox keys this person may read, or null for all of them.</summary>
    public static async Task<HashSet<string>?> ReadableAsync(IApplicationDbContext context, ICurrentUser user, CancellationToken ct)
    {
        if (SeesAll(user)) return null;
        var own = await OwnMailboxAsync(context, user, ct);
        return string.IsNullOrWhiteSpace(own) ? [] : new HashSet<string>([own], StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Whether this person may send from, or delete in, the given mailbox.</summary>
    public static async Task<bool> CanUseAsync(IApplicationDbContext context, ICurrentUser user, string? accountKey, CancellationToken ct)
    {
        if (ManagesAll(user)) return true;
        var own = await OwnMailboxAsync(context, user, ct);
        return !string.IsNullOrWhiteSpace(own) && string.Equals(own, accountKey, StringComparison.OrdinalIgnoreCase);
    }
}

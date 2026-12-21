using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Mail;

/// <summary>
/// Who reaches which company mailbox. Administrators (the super admin included) see and use every mailbox; any other
/// staff member reaches only the mailboxes an administrator ticked on their profile — reading, sending and deleting.
/// </summary>
public static class MailAccess
{
    public static bool SeesAll(ICurrentUser user) => user.Role == Roles.Admin || user.IsSuperAdmin;

    public static IReadOnlyList<string> Split(string? keys) =>
        string.IsNullOrWhiteSpace(keys) ? [] : keys.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static async Task<IReadOnlyList<string>> OwnMailboxesAsync(IApplicationDbContext context, ICurrentUser user, CancellationToken ct) =>
        Split(await context.AdminUsers.AsNoTracking().Where(u => u.Id == user.UserId).Select(u => u.MailboxKeys).FirstOrDefaultAsync(ct));

    /// <summary>The mailbox keys this person may read, or null for all of them.</summary>
    public static async Task<HashSet<string>?> ReadableAsync(IApplicationDbContext context, ICurrentUser user, CancellationToken ct) =>
        SeesAll(user) ? null : new HashSet<string>(await OwnMailboxesAsync(context, user, ct), StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether this person may send from, or delete in, the given mailbox.</summary>
    public static async Task<bool> CanUseAsync(IApplicationDbContext context, ICurrentUser user, string? accountKey, CancellationToken ct) =>
        SeesAll(user) || (await OwnMailboxesAsync(context, user, ct)).Contains(accountKey ?? "", StringComparer.OrdinalIgnoreCase);
}

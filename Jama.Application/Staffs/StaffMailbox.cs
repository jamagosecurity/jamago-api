using Jama.Application.Options;

namespace Jama.Application.Staffs;

/// <summary>Checks the company mailboxes chosen on a staff profile against the mailboxes in the Mail settings.</summary>
internal static class StaffMailbox
{
    /// <summary>The chosen keys as stored (comma-separated, in settings order), or null for none.</summary>
    public static string? Resolve(IReadOnlyList<string>? keys, MailSettings? settings, out string? error)
    {
        error = null;
        var wanted = (keys ?? []).Select(k => k?.Trim()).Where(k => !string.IsNullOrEmpty(k)).ToList();
        if (wanted.Count == 0) return null;
        var accounts = settings?.Accounts ?? [];
        var unknown = wanted.FirstOrDefault(k => !accounts.Any(a => string.Equals(a.Key, k, StringComparison.OrdinalIgnoreCase)));
        if (unknown is not null)
        {
            error = $"The company mailbox \"{unknown}\" does not exist.";
            return null;
        }
        return string.Join(',', accounts.Where(a => wanted.Contains(a.Key, StringComparer.OrdinalIgnoreCase)).Select(a => a.Key));
    }
}

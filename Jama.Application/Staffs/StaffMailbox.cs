using Jama.Application.Options;

namespace Jama.Application.Staffs;

/// <summary>Checks the company mailbox chosen on a staff profile against the mailboxes in the Mail settings.</summary>
internal static class StaffMailbox
{
    public static string? Resolve(string? key, MailSettings? settings, out string? error)
    {
        error = null;
        var wanted = key?.Trim();
        if (string.IsNullOrEmpty(wanted)) return null;
        var match = settings?.Accounts.FirstOrDefault(a => string.Equals(a.Key, wanted, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            error = "That company mailbox does not exist.";
            return null;
        }
        return match.Key;
    }
}

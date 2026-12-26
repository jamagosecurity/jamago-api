using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Application.Mail;
using Jama.Domain.Entities;
using Jama.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Tests.Mail;

/// <summary>Administrators and mail.read holders reach every mailbox; other staff only the one on their profile.</summary>
public class MailAccessTests
{
    private sealed class User(Guid id, string role, bool superAdmin = false, params string[] grants) : ICurrentUser
    {
        public Guid UserId => id;
        public string DisplayName => "Test";
        public string Role => role;
        public bool Has(string permission) => grants.Contains(permission);
        public bool IsSuperAdmin => superAdmin;
    }

    private static ApplicationDbContext Db() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task Only_admins_see_every_mailbox()
    {
        using var db = Db();
        Assert.Null(await MailAccess.ReadableAsync(db, new User(Guid.NewGuid(), Roles.Admin, true), default));
        // mail.read alone no longer opens every mailbox: it is the ticked mailboxes that count.
        Assert.Empty((await MailAccess.ReadableAsync(db, new User(Guid.NewGuid(), Roles.Staff, false, Permissions.MailRead), default))!);
    }

    [Fact]
    public async Task Staff_reach_only_the_mailboxes_ticked_for_them()
    {
        using var db = Db();
        var id = Guid.NewGuid();
        db.AdminUsers.Add(new AdminUser { Id = id, Email = "k@example.com", FullName = "Khemaies", Role = Roles.Staff, MailboxKeys = "khemaies,support" });
        db.AdminUsers.Add(new AdminUser { Id = Guid.NewGuid(), Email = "n@example.com", FullName = "None", Role = Roles.Staff });
        await db.SaveChangesAsync();
        var k = new User(id, Roles.Staff);

        Assert.Equal(new HashSet<string>(["khemaies", "support"]), await MailAccess.ReadableAsync(db, k, default));
        Assert.True(await MailAccess.CanUseAsync(db, k, "support", default));
        Assert.True(await MailAccess.CanUseAsync(db, k, "KHEMAIES", default));
        Assert.False(await MailAccess.CanUseAsync(db, k, "info", default));

        var other = new User(db.AdminUsers.Single(u => u.FullName == "None").Id, Roles.Staff);
        Assert.Empty((await MailAccess.ReadableAsync(db, other, default))!);
        Assert.False(await MailAccess.CanUseAsync(db, other, "khemaies", default));
    }
}

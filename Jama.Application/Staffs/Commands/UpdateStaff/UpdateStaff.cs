using Jama.Application.Auth;
using Jama.Application.Boqs;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Domain.Entities;
using Jama.Application.Staffs;
using MediatR;
using Jama.Application.Options;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Staffs.Commands.UpdateStaff;

public record UpdateStaffCommand : IRequest<TypedResult<string>>
{
    public Guid Id { get; init; }
    public string? FullName { get; init; }
    public string? Email { get; init; }
    public string? Password { get; init; }
    public StaffDepartment? Department { get; init; }
    /// <summary>Show this person in the public "Our Team" section.</summary>
    public bool IsActive { get; init; }
    /// <summary>
    /// Whether the login account is enabled. Kept separate from <see cref="IsActive"/>:
    /// internal staff (inspectors, coordinators) need to sign in without being
    /// published to the marketing site, and hiding someone from the website should
    /// never silently lock them out.
    /// </summary>
    public bool CanSignIn { get; init; } = true;

    /// <summary>The company mailboxes this person uses (keys from the Mail settings); empty for none.</summary>
    public IReadOnlyList<string>? MailboxKeys { get; init; }
}

public class UpdateStaffCommandHandler : IRequestHandler<UpdateStaffCommand, TypedResult<string>>
{
    private readonly IApplicationDbContext _context;
    private readonly IPasswordHasher _passwordHasher;

    private readonly MailSettings? _mail;

    public UpdateStaffCommandHandler(IApplicationDbContext context, IPasswordHasher passwordHasher, IOptions<MailSettings>? mail = null)
    {
        _context = context;
        _passwordHasher = passwordHasher;
        _mail = mail?.Value;
    }

    public async Task<TypedResult<string>> Handle(UpdateStaffCommand request, CancellationToken cancellationToken)
    {
        var entity = await _context.Staff
            .Include(s => s.Account)
            .FirstOrDefaultAsync(s => s.Id == request.Id, cancellationToken);

        if (entity is null)
        {
            return TypedResult<string>.Failure("Staff member not found.");
        }

        var mailbox = StaffMailbox.Resolve(request.MailboxKeys, _mail, out var mailboxError);
        if (mailboxError is not null) return TypedResult<string>.Failure(mailboxError);

        var fullName = request.FullName!.Trim();
        var email = request.Email!.Trim().ToLowerInvariant();

        if (entity.Account is null)
        {
            var account = new AdminUser
            {
                Id = Guid.CreateVersion7(),
                Email = email,
                FullName = fullName,
                Role = request.Department.ToAuthRole(),
                IsActive = request.CanSignIn,
            };
            account.PasswordHash = _passwordHasher.Hash(account, request.Password!);
            entity.AdminUserId = account.Id;
            entity.Account = account;
            _context.AdminUsers.Add(account);
        }
        else
        {
            // Quotations keep a copy of the person's name; a new name or email has to reach them too.
            var renamed = !string.Equals(entity.Account.FullName, fullName, StringComparison.Ordinal)
                || !string.Equals(entity.Account.Email, email, StringComparison.Ordinal);

            entity.Account.Email = email;
            entity.Account.FullName = fullName;
            if (renamed)
            {
                await BoqNames.RenameAsync(_context, entity.Account, cancellationToken);
            }
            entity.Account.IsActive = request.CanSignIn;
            entity.Account.UpdatedAt = DateTime.UtcNow;

            if (!string.IsNullOrWhiteSpace(request.Password))
            {
                entity.Account.PasswordHash = _passwordHasher.Hash(entity.Account, request.Password);
            }

            entity.Account.Role = request.Department.ToAuthRole();
        }

        entity.Account.MailboxKeys = mailbox;

        entity.FullName = fullName;
        entity.Department = request.Department?.ToDisplayName();
        entity.IsActive = request.IsActive;
        entity.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

        return TypedResult<string>.Success(entity.Id.ToString());
    }
}

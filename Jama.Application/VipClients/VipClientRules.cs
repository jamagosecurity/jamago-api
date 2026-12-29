using FluentValidation;

namespace Jama.Application.VipClients;

/// <summary>The fields of the VIP client form, for the create and update commands.</summary>
public interface IVipClientFields
{
    string? ClientName { get; }
    string? ProjectName { get; }
    string? Email { get; }
    string? Password { get; }
    string? FolderName { get; }
}

internal static class VipClientRules
{
    /// <summary>The rules every VIP client form follows, on create and on update.</summary>
    internal static void AddFieldRules<T>(AbstractValidator<T> validator) where T : IVipClientFields
    {
        validator.RuleFor(v => v.ClientName)
            .NotEmpty().WithMessage("Client name is required.")
            .MaximumLength(200).WithMessage("Client name must be 200 characters or fewer.");

        validator.RuleFor(v => v.ProjectName)
            .NotEmpty().WithMessage("Project name is required.")
            .MaximumLength(200).WithMessage("Project name must be 200 characters or fewer.");

        validator.RuleFor(v => v.Email)
            .NotEmpty().WithMessage("Email is required.")
            .EmailAddress().WithMessage("Enter a valid email address.")
            .MaximumLength(200).WithMessage("Email must be 200 characters or fewer.");

        validator.RuleFor(v => v.FolderName)
            .MaximumLength(400).WithMessage("Folder name must be 400 characters or fewer.");
    }
}

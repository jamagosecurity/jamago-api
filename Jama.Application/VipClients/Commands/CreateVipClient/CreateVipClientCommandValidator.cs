using FluentValidation;
using Jama.Application.Common;

namespace Jama.Application.VipClients.Commands.CreateVipClient;

public sealed class CreateVipClientCommandValidator : AbstractValidator<CreateVipClientCommand>
{
    public CreateVipClientCommandValidator()
    {
        VipClientRules.AddFieldRules(this);

        RuleFor(v => v.Password).NotEmpty().WithMessage("Password is required.");
        PasswordRules.Strong(RuleFor(v => v.Password))
            .When(v => !string.IsNullOrEmpty(v.Password));
    }
}

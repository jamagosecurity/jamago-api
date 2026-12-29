using FluentValidation;
using Jama.Application.Common;

namespace Jama.Application.VipClients.Commands.UpdateVipClient;

public sealed class UpdateVipClientCommandValidator : AbstractValidator<UpdateVipClientCommand>
{
    public UpdateVipClientCommandValidator()
    {
        RuleFor(v => v.Id).NotEmpty().WithMessage("A client id is required.");
        VipClientRules.AddFieldRules(this);

        // Blank means "keep the current password", so strength only applies when
        // one was actually supplied.
        PasswordRules.Strong(RuleFor(v => v.Password))
            .When(v => !string.IsNullOrWhiteSpace(v.Password));
    }
}

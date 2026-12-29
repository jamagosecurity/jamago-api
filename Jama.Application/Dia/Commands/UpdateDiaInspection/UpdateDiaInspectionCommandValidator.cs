using FluentValidation;

namespace Jama.Application.Dia.Commands.UpdateDiaInspection;

public sealed class UpdateDiaInspectionCommandValidator : AbstractValidator<UpdateDiaInspectionCommand>
{
    public UpdateDiaInspectionCommandValidator()
    {
        RuleFor(x => x.Id).NotEmpty().WithMessage("A DIA inspection id is required.");
        DiaRequestSupport.AddFieldRules(this);
    }
}

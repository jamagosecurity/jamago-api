using FluentValidation;

namespace Jama.Application.Dia.Commands.CreateDiaInspection;

public sealed class CreateDiaInspectionCommandValidator : AbstractValidator<CreateDiaInspectionCommand>
{
    public CreateDiaInspectionCommandValidator() => DiaRequestSupport.AddFieldRules(this);
}

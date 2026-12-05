using FluentValidation;

namespace Modules.Defaults.Presentation;

internal sealed class CreateExampleRequestValidator : AbstractValidator<CreateExampleRequest>
{
    public CreateExampleRequestValidator()
    {
        RuleFor(request => request.Name).NotEmpty().OverridePropertyName("name");
    }
}

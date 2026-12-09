using FluentValidation;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Conversations;
using RiseUp.Entities.Startups;
using RiseUp.Facade.Common;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.TeamAccounts;

public sealed class CreateTeamAccountRequestValidator : AbstractValidator<CreateTeamAccountRequest>
{
    public CreateTeamAccountRequestValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Designation).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Designation).Must(value => value is null || !new[] { "advisor", "adviser", "mentor" }.Any(role => value.Contains(role, StringComparison.OrdinalIgnoreCase)))
            .WithMessage("Choose a team role. Advisor and mentor listings are not supported.");
        RuleFor(x => x).Must(x => x.IsCofounder || !(x.Designation ?? "").Replace("-", "").Replace(" ", "").Contains("cofounder", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Select Co-founder for this role so identity verification is required.");
        RuleFor(x => x.Username).NotEmpty().Matches("^[a-z0-9._]{3,30}$").WithMessage("Username: 3–30 lowercase letters, digits, dots or underscores.");
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.GroupMode).IsInEnum();
        RuleFor(x => x.Password).Must(PasswordPolicy.IsValid).WithMessage(PasswordPolicy.Requirements)
            .MaximumLength(100).When(x => !string.IsNullOrEmpty(x.Password));
        RuleFor(x => x.LinkedInUrl).MaximumLength(200);
    }
}

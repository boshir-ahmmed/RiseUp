using FluentValidation;
using RiseUp.Entities.Common;
using RiseUp.Framework.Constants;

namespace RiseUp.Facade.Startups;

public sealed class UpdateStartupRequestValidator : AbstractValidator<UpdateStartupRequest>
{
    public UpdateStartupRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Tagline).MaximumLength(BusinessRules.TaglineMax);
        RuleFor(x => x.Description).MaximumLength(BusinessRules.DescriptionMax);
        RuleFor(x => x.Industry).MaximumLength(60);
        RuleFor(x => x.BusinessModel).MaximumLength(200);
        RuleFor(x => x.Tags).MaximumLength(300);
        RuleFor(x => x.Location).MaximumLength(80);
        RuleFor(x => x.FoundingYear).InclusiveBetween(1950, 2100).When(x => x.FoundingYear.HasValue && x.FoundingYear != 0);
        RuleFor(x => x.FundingGoalBdt).PrecisionScale(18, 2, true).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Website).MaximumLength(200).Must(url => string.IsNullOrWhiteSpace(url) || Profiles.ProfessionalProfile.SafeLink(url))
            .WithMessage("Enter a website address starting with https:// or http://, or leave it blank.");
        RuleFor(x => x.Country).MaximumLength(38);
        RuleFor(x => x.City).MaximumLength(40);
        RuleFor(x => x.ProductStage).IsInEnum().When(x => x.ProductStage.HasValue);
        RuleFor(x => x.PublicationStatus).IsInEnum().When(x => x.PublicationStatus.HasValue);
        RuleFor(x => x.LegalStructure).IsInEnum();
        RuleFor(x => x.Stage).IsInEnum();
    }
}

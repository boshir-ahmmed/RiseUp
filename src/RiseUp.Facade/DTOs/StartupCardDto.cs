using FluentValidation;
using RiseUp.Entities.Common;
using RiseUp.Framework.Constants;

namespace RiseUp.Facade.Startups;

public sealed record TrendingStartupDto(int Id, string Name, string Industry, string Location, int ColorIndex, string? LogoUrl, int RecentViews, int TotalViews);

public sealed record StartupCardDto(int Id, string Name, string Tagline, string Description, string Industry, FundingStage Stage, string Location,
    VerificationStatus Status, int Views, int ColorIndex, string? LogoUrl = null, string? CoverUrl = null);

using RiseUp.Entities.Common;
using RiseUp.Entities.Investors;

namespace RiseUp.Facade.Investors;

public sealed record InvestorProfilePageDto(InvestorDetailDto Detail, PitchActivity Activity, StartupFitDto? Fit,
    InvestorRequestDto? Request, IReadOnlyList<RelatedInvestorDto> Similar);
public sealed record StartupFitDto(string Name, string Sector, FundingStage Stage, bool SectorMatch, bool StageMatch,
    decimal? FundingGoalBdt);
public sealed record InvestorRequestDto(int Id, RequestType Type, RequestStatus Status, DateTime SentAt, DateTime ExpiresAt,
    DateTime? OpenedAt, int UnansweredQuestions, bool NeedsInformation);
public sealed record RelatedInvestorDto(int Id, string Name, string Firm, string? Photo, int ColorIndex,
    IReadOnlyList<string> SharedSectors, IReadOnlyList<FundingStage> SharedStages);
public sealed record InvestmentPreferences(string? Thesis, string? Sectors, FundingStage[]? Stages,
    decimal? MinimumBdt, decimal? MaximumBdt, string? InvestorType = null, bool AnyIndustry = false, bool AnyStage = false, bool AcceptNoFeePledge = false);

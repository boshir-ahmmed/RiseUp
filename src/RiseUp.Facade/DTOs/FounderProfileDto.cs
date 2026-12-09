namespace RiseUp.Facade.Profiles;

public sealed record FounderProfileDto(TeamCard Founder, int StartupId, string StartupName,
    int ColorIndex, string? LogoUrl, bool IsPublic, bool CanEdit);

public sealed record ProfessionalProfileDetails(TeamCard Member, int StartupId, string StartupName, int ColorIndex, string? LogoUrl);

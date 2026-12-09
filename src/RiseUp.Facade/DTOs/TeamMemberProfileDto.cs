namespace RiseUp.Facade.Profiles;

/// <summary>Only public professional fields; account credentials and contact details are never included.</summary>
public sealed record TeamMemberProfileDto(TeamCard Member, int StartupId, string StartupName,
    int ColorIndex, string? LogoUrl, bool IsPublic, bool CanEdit, bool CanManage);

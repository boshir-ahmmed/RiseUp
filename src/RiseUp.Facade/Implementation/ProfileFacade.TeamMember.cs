using RiseUp.Entities.Common;
using RiseUp.Facade.Common;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Profiles;

public sealed partial class ProfileFacade
{
    public async Task<Result<TeamMemberProfileDto>> GetTeamMemberAsync(Actor viewer, int teamAccountId, CancellationToken ct = default)
    {
        var member = await team.GetByIdAsync(teamAccountId, ct);
        if (member is null || member.Status == TeamAccountStatus.Deleted) return Guard.NotFound("Team member");
        var startup = await startups.GetByIdAsync(member.StartupId, ct);
        if (startup is null || startup.IsDeleted || startup.IsSuspended) return Guard.NotFound("Team member");

        var canManage = viewer.IsFounder && viewer.StartupId == startup.Id && viewer.AccountId == startup.OwnerAccountId;
        var canEdit = viewer.IsTeamMember && viewer.TeamAccountId == member.Id && member.Status == TeamAccountStatus.Active;
        var isPublic = startup.PublicationStatus == PublicationStatus.Published && TeamProfilePresentation.IsListed(member, clock.UtcNow);
        if (!isPublic && !canManage && !canEdit) return Guard.NotFound("Team member");

        var profile = await profiles.GetForTeamAsync(member.Id, ct);
        return Result.Success(new TeamMemberProfileDto(TeamProfilePresentation.Card(member, profile, startup.Name),
            startup.Id, startup.Name, startup.ColorIndex, profile?.LogoMediaId is int logo ? UrlRewrite.Media(logo) : null,
            isPublic, canEdit, canManage));
    }
}

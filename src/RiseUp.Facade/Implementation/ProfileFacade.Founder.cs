using RiseUp.Entities.Common;
using RiseUp.Facade.Common;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Profiles;

public sealed partial class ProfileFacade
{
    public async Task<Result<FounderProfileDto>> GetFounderAsync(Actor viewer, int startupId, CancellationToken ct = default)
    {
        var startup = await startups.GetByIdAsync(startupId, ct);
        if (startup is null || startup.IsDeleted || startup.IsSuspended) return Guard.NotFound("Founder");
        var founder = await accounts.GetByIdAsync(startup.OwnerAccountId, ct);
        if (founder is null || founder.IsSuspended || founder.DeletedAtUtc.HasValue) return Guard.NotFound("Founder");
        var canEdit = viewer.IsFounder && viewer.AccountId == founder.Id && viewer.StartupId == startup.Id;
        var isPublic = startup.PublicationStatus == PublicationStatus.Published;
        if (!isPublic && !canEdit) return Guard.NotFound("Founder");
        var profile = await profiles.GetForAccountAsync(founder.Id, ct);
        return Result.Success(new FounderProfileDto(FounderProfilePresentation.Card(founder, startup, profile, clock.UtcNow),
            startup.Id, startup.Name, startup.ColorIndex, profile?.LogoMediaId is int logo ? UrlRewrite.Media(logo) : null, isPublic, canEdit));
    }
}

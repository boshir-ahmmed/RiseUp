using RiseUp.Facade.Common;
using RiseUp.Facade.Startups;
using RiseUp.Facade.Verification;
using RiseUp.Web.UI.ViewModels;

namespace RiseUp.Web.UI.Infrastructure;

internal static class FounderEvidence
{
    public static async Task<EvidencePageViewModel?> ForFounderAsync(this IProfileEvidenceFacade evidence,
        Actor actor, IStartupFacade startups, CancellationToken ct)
    {
        if (!actor.IsFounder || actor.StartupId is not int id) return null;

        // ListAsync prepares the baseline for a newly declared structure before we read its progress.
        var items = await evidence.ListAsync(actor, ct);
        var detail = await startups.GetDetailAsync(actor, id, actor.ViewerKey, ct);
        if (detail.IsFailure || detail.Value is not { ViewerIsOwner: true } owner) return null;
        return new(items, new Dictionary<int, string> { [id] = owner.Name },
            owner.BusinessVerification, owner.LegalStructure);
    }
}

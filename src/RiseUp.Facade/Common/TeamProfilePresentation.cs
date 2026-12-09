using RiseUp.Entities.Common;
using RiseUp.Entities.Profiles;
using RiseUp.Entities.Startups;
using RiseUp.Facade.Profiles;
using RiseUp.Framework.Constants;

namespace RiseUp.Facade.Common;

/// <summary>Shared publication rules and presentation for team cards and individual profiles.</summary>
internal static class TeamProfilePresentation
{
    public static bool IsListed(TeamAccount member, DateTime now) =>
        member.Status == TeamAccountStatus.Active && member.ShowOnStartupPage && member.ListingApprovedAtUtc.HasValue &&
        (!member.IsCofounder || member.IdentityVerifiedUntilUtc > now);

    public static string ListingStatus(TeamAccount member, DateTime now) =>
        member.Status != TeamAccountStatus.Active ? "Inactive account" :
        !member.ShowOnStartupPage ? "Hidden by startup owner" :
        !member.ListingApprovedAtUtc.HasValue ? "Awaiting member approval" :
        member.IsCofounder && !(member.IdentityVerifiedUntilUtc > now) ? "Co-founder identity verification required" :
        "Ready for public listing";

    public static ProfessionalProfile Details(TeamAccount member, MemberProfile? profile, string startupName)
    {
        var details = ProfessionalProfile.Read(profile?.ProfessionalJson) ?? new ProfessionalProfile { City = profile?.Location };
        details.Headline = string.IsNullOrWhiteSpace(profile?.Headline) ? $"{member.Designation} · {startupName}" : profile.Headline;
        details.Bio = profile?.Bio;
        if (profile?.ProfessionalJson is null)
        {
            var link = profile?.LinkUrl ?? member.LinkedInUrl;
            if (ProfessionalProfile.SafeLink(link)) details.Links.Add(new ProfileLink { Platform = profile?.LinkUrl is null ? "LinkedIn" : "Website", Url = link });
        }
        return details;
    }

    public static TeamCard Card(TeamAccount member, MemberProfile? profile, string startupName) =>
        new(member.FullName, member.IsCofounder ? "Co-founder" : member.Designation,
            profile?.PhotoMediaId is int photo ? UrlRewrite.Media(photo) : null, Details(member, profile, startupName), member.Id);
}

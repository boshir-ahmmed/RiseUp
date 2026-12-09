using RiseUp.Entities.Identity;
using RiseUp.Entities.Profiles;
using RiseUp.Entities.Startups;
using RiseUp.Facade.Profiles;
using RiseUp.Framework.Constants;

namespace RiseUp.Facade.Common;

internal static class FounderProfilePresentation
{
    public static TeamCard Card(UserAccount founder, Startup startup, MemberProfile? profile, DateTime now)
    {
        var details = ProfessionalProfile.Read(profile?.ProfessionalJson) ?? new ProfessionalProfile { City = profile?.Location };
        details.Headline = profile?.Headline;
        details.Bio = profile?.Bio;
        if (profile?.ProfessionalJson is null && ProfessionalProfile.SafeLink(profile?.LinkUrl))
            details.Links.Add(new ProfileLink { Platform = "Website", Url = profile!.LinkUrl });
        var role = details.FounderRole ?? "Founder";
        if (role == "Co-founder" && !startup.IsActiveVerifiedAt(now)) role = "Founder";
        var photo = profile?.PhotoMediaId is int id && profile.ReviewedPortraitId == id ? UrlRewrite.Media(id) : null;
        return new(founder.PublicName ?? "Founder", role, photo, details, FounderStartupId: startup.Id);
    }
}

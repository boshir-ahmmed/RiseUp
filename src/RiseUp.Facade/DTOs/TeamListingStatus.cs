namespace RiseUp.Facade.Profiles;

public sealed record TeamListingStatus(bool OwnerSelected, bool MemberApproved, bool IsCofounder,
    bool IdentityVerified, bool AccountActive, bool StartupPublished)
{
    public bool IsPublic => OwnerSelected && MemberApproved && AccountActive && StartupPublished && (!IsCofounder || IdentityVerified);
    public string Summary => !AccountActive ? "Your team account is inactive." :
        !StartupPublished ? "Your startup is not publicly available yet." :
        !OwnerSelected ? "Your founder has hidden your listing." :
        !MemberApproved ? "Approve your listing below to make it visible." :
        IsCofounder && !IdentityVerified ? "Your co-founder identity verification is still required." :
        "Your card and detailed profile are visible to visitors and investors.";
}

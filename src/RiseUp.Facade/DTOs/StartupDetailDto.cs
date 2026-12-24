using FluentValidation;
using RiseUp.Entities.Common;
using RiseUp.Framework.Constants;

namespace RiseUp.Facade.Startups;


/// <summary>Restricted fields are null unless the caller may see them — they are never rendered and hidden with CSS.</summary>
public sealed record StartupDetailDto(int Id, string Name, string Tagline, string Description, string Industry, FundingStage Stage, string Location,
    int FoundingYear, string? BusinessModel, string? Website, IReadOnlyList<string> Tags, VerificationStatus Status, DateTime? VerifiedUntilUtc, int Views, int ColorIndex,
    decimal? FundingGoalBdt, IReadOnlyList<(string Name, string Value)>? Metrics, string? OwnerName, string? ContactEmail, string? ContactPhone,
    bool ViewerIsOwner, bool ViewerIsConnected, bool ViewerCanInvite, string? LogoUrl = null, string? CoverUrl = null,
    string? OwnerPhotoUrl = null, string? OwnerLogoUrl = null, int? PendingPitchRequestId = null, bool InvitationPending = false, string? FounderPublicName = null, IReadOnlyList<Profiles.TeamCard>? Team = null, bool PhoneVerified = false, string Country = "", string City = "", ProductStage? ProductStage = null,
    PublicationStatus PublicationStatus = PublicationStatus.Draft, bool IsRaising = false,
    LegalStructure LegalStructure = LegalStructure.Unregistered,
    IReadOnlyList<StartupMetricDto>? PublicMetrics = null, Verification.BusinessVerification? BusinessVerification = null, int? ConversationId = null);

public sealed record StartupMetricDto(int Id, string Name, string Value, DateOnly? Period, DateTime UpdatedAt);

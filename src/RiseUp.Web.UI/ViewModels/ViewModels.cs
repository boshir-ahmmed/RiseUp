using RiseUp.Entities.Connections;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using RiseUp.Entities.Common;
using RiseUp.Entities.Abstractions;
using RiseUp.Facade.ConfidentialDocuments;
using RiseUp.Facade.ConnectionRequests;
using RiseUp.Facade.Conversations;
using RiseUp.Facade.Discovery;
using RiseUp.Facade.Investors;
using RiseUp.Facade.Moderation;
using RiseUp.Facade.Payments;
using RiseUp.Facade.Pitching;
using RiseUp.Facade.Profiles;
using RiseUp.Facade.Posts;
using RiseUp.Facade.Promotions;
using RiseUp.Facade.Startups;
using RiseUp.Facade.TeamAccounts;
using RiseUp.Facade.Verification;
using RiseUp.Facade.Wallets;
using RiseUp.Framework;
using RiseUp.Framework.Constants;

namespace RiseUp.Web.UI.ViewModels;

// Views bind to these view models / Facade DTOs only — never to entities (fixes legacy `Login(User user)` binding).

public sealed class LoginViewModel
{
    [Required, Display(Name = "Email or team username")] public string Identifier { get; set; } = "";
    [Required, DataType(DataType.Password)] public string Password { get; set; } = "";
    public bool RememberMe { get; set; }
    public string? ReturnUrl { get; set; }
}

public sealed class MfaViewModel
{
    [Required, StringLength(6, MinimumLength = 6)] public string? Code { get; set; }
    public string? ReturnUrl { get; set; }
    public bool DemoHint { get; set; }
}

public sealed class RegisterViewModel
{
    public PrimaryRole Role { get; set; }
    [Required, StringLength(150), Display(Name = "Full legal name")] public string FullName { get; set; } = "";
    [Required, EmailAddress, StringLength(256)] public string Email { get; set; } = "";
    [Required, Phone, StringLength(30), Display(Name = "Mobile number")] public string Phone { get; set; } = "";
    [Required, StringLength(100, MinimumLength = PasswordPolicy.MinimumLength), DataType(DataType.Password)] public string Password { get; set; } = "";
    [StringLength(60)] public string? PublicName { get; set; }
    [Display(Name = "Startup name"), StringLength(100)] public string? StartupName { get; set; }
    [Display(Name = "Firm / affiliation"), StringLength(150)] public string? Affiliation { get; set; }
    [Range(typeof(bool), "true", "true", ErrorMessage = "You must accept the Terms and Privacy Policy.")] public bool AcceptTerms { get; set; }
}

public sealed record FeedViewModel(IReadOnlyList<FeedItemDto> Posts, IReadOnlyList<TrendingStartupDto> Trending, IReadOnlyList<InvestorCardDto> Investors,
    MatchList? Recommended, string Tab, PostCategory? Category, int Take, IReadOnlyList<SpotlightDto> Spotlight, IReadOnlyList<FeedItemDto> Reels);
public sealed record ProfileSuggestion(int Id, string Kind, string Name, string Detail, string? Photo, bool? Accepting)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PitchStatus { get; init; }
    public string Href => $"/{Kind}/{Id}";
}
public sealed record ProfileSearchViewModel(string Query, IReadOnlyList<ProfileSuggestion> Results);

public sealed record StartupSearchViewModel(SearchStartupsRequest Query, PagedResult<StartupCardDto> Result);
public sealed record StartupDetailViewModel(StartupDetailDto Startup, ProfilePublications Publications, SpotlightDto? Spotlight, IReadOnlyList<PublishedInvestment> Investments);
public sealed record ProfilePublications(IReadOnlyList<FeedItemDto> Items, VideoDto? Teaser, bool Reels, string Path);
public sealed record PersonalProfileViewModel(MyProfileDto Profile, ProfilePublications? Publications);

public sealed class DashboardViewModel
{
    public string PrivateGreetingName { get; set; } = "";
    public IReadOnlyList<RequestDto> Requests { get; set; } = [];
    public IReadOnlyList<ConversationSummaryDto> Conversations { get; set; } = [];
    public MatchList? Matches { get; set; }
    public WalletDto? Wallet { get; set; }
    public IReadOnlyList<PromotionDto> Promotions { get; set; } = [];
    public IReadOnlyList<TeamAccountDto> Team { get; set; } = [];
    public StartupDetailDto? Startup { get; set; }
    public InvestorDetailDto? Investor { get; set; }
    public int InvitationsUsedToday { get; set; }
}

public sealed record DiscoverViewModel(string Query, bool UsedFallback, IReadOnlyList<MatchItem> Matches, IReadOnlySet<int> Shortlisted, IReadOnlyList<MatchItem> AllMatches);

public sealed class PitchStudioViewModel
{
    public IReadOnlyDictionary<int, string> PitchRestrictions { get; init; } = new Dictionary<int, string>();
    public IReadOnlyDictionary<string, string[]> SubmittedFields { get; set; } = new Dictionary<string, string[]>();
    public decimal StartupGoalBdt { get; set; }
    public bool StartupPublished { get; set; }
    public string Tab { get; set; } = "package";
    public PitchPackageDto Package { get; set; } = null!;
    public IReadOnlyList<InvestorCardDto> Investors { get; set; } = [];
    public IReadOnlyList<DraftDto> Drafts { get; set; } = [];
    public IReadOnlyList<SentPitchDto> Sent { get; set; } = [];
    public WalletDto? Wallet { get; set; }
    public bool StartupVerified { get; set; }
    public int? ToInvestorId { get; set; }
    public int? EditDraftId { get; set; }
    public string? SubmittedNote { get; set; }
    public int[]? SelectedDocuments { get; set; }
    public string IdempotencyKey { get; set; } = "";
}

public sealed class RequestsViewModel
{
    public IReadOnlyList<RequestDto> Items { get; set; } = [];
    public int InvitationsUsedToday { get; set; }
    public bool ReceivePitches { get; set; }
}

public sealed record ConversationsViewModel(IReadOnlyList<ConversationSummaryDto> List, IReadOnlyDictionary<int, int> Unread, ConversationDto? Selected, IReadOnlyList<TeamAccountDto> Team, IReadOnlyList<MeetingDto>? Meetings = null);
public sealed record LibraryViewModel(IReadOnlyList<DocumentDto> Documents, IReadOnlyList<(int InvestorId, string Name)> ConnectedInvestors);
/// <summary>The list and chart of published investments: a startup's investors, or the startups an investor backed.</summary>
public sealed record InvestmentPanel(IReadOnlyList<PublishedInvestment> Rows, bool Investors, decimal? Goal = null, bool Raising = false, string? Ticket = null);
public sealed record InvestorDetailViewModel(InvestorProfilePageDto Profile, ProfilePublications Publications, IReadOnlyList<PublishedInvestment> Investments);
public sealed record CampaignsViewModel(IReadOnlyList<PromotionDto> Campaigns, PromotionStatus? Status, int PurchasedBalance);

public sealed record MyPostsViewModel(IReadOnlyList<OwnPostDto> Posts, IReadOnlyList<PromotionDto> Promotions, WalletDto? Wallet, int? EditId,
    string Tab, string PublisherName, VideoDto? Teaser, bool PublicTeaser, IReadOnlyList<(int Days, int Cost)> Packages, string? LogoUrl, bool StartupPublished = true);

public sealed record ReelsViewModel(IReadOnlyList<FeedItemDto> Reels, IReadOnlyList<SpotlightDto> Teasers);
public sealed record FinanceOrdersViewModel(IReadOnlyList<OrderDto> Orders, string Query, PaymentStatus? Status, bool IsSimulator);

public sealed record CheckoutViewModel(WalletDto Wallet, PackageDto Package, string Review, bool Sandbox, BillingAddress? Billing);
public sealed record ReceiptViewModel(WalletDto Wallet, OrderDto Order, RiseUp.Entities.Abstractions.PaymentMode Mode);
public sealed record WalletViewModel(WalletDto Wallet, IReadOnlyList<PackageDto> Packages, IReadOnlyList<OrderDto> Orders, RiseUp.Entities.Abstractions.PaymentMode Mode);

public sealed class SettingsViewModel
{
    public StartupDetailDto? Startup { get; set; }
    public InvestorDetailDto? Investor { get; set; }
}

public sealed record AdminOverviewViewModel(AdminRole Role, int PendingVerifications, int OpenTransfers, int OpenReports, int OrdersNeedingReview, int AuditEntries);
public sealed record VerificationQueueViewModel(IReadOnlyList<ApplicationDto> Applications, IReadOnlyList<TransferDto> Transfers, IReadOnlyList<RiseUp.Entities.Abstractions.PortraitReview> Portraits);

public sealed record NameChangesViewModel(IReadOnlyList<NameChangeDto> Requests);

public sealed record VerificationPageViewModel(ApplicantStatusDto Identity, EvidencePageViewModel? FounderEvidence);

public sealed record EvidencePageViewModel(IReadOnlyList<RiseUp.Entities.Verification.ProfileEvidence> Items,
    IReadOnlyDictionary<int, string> StartupNames, RiseUp.Facade.Verification.BusinessVerification? Business,
    RiseUp.Entities.Common.LegalStructure? OwnerStructure);

public sealed record BusinessPage(BusinessCase Case, Dictionary<string, string>? Input = null,
    BusinessReview? Review = null, string? Error = null);

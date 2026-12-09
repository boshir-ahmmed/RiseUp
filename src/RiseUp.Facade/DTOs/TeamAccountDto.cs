using FluentValidation;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Conversations;
using RiseUp.Entities.Startups;
using RiseUp.Facade.Common;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.TeamAccounts;

public sealed record TeamAccountDto(int Id, string FullName, string Designation, string Username, string Email, TeamAccountStatus Status, IReadOnlyList<int> ConversationIds,
    string? LinkedInUrl, TeamGroupMode GroupMode, IReadOnlyList<int> GroupIds, bool IsCofounder = false, bool ListingApproved = false, bool IdentityVerified = false,
    bool ShowOnStartupPage = true, string ListingStatus = "");

using FluentValidation;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Startups;
using RiseUp.Entities.Verification;
using RiseUp.Facade.Common;
using RiseUp.Facade.Promotions;
using RiseUp.Framework;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.Startups;

public sealed class StartupFacade(IStartupRepository startups, IInvestorRepository investors, IUserAccountRepository accounts,
    IConnectionRepository connections, Verification.IProfileEvidenceFacade evidence, IPromotionFacade promotions, IUnitOfWork uow, IClock clock,
    IValidator<UpdateStartupRequest> validator, ActivityRecorder activity, IProfileRepository profiles, ITeamAccountRepository team) : IStartupFacade
{
    public async Task<PagedResult<StartupCardDto>> SearchAsync(Actor actor, SearchStartupsRequest request, CancellationToken ct = default)
    {
        var page = new PageRequest(request.Page, request.PageSize);
        var text = request.Text?.Trim();
        if (text?.Length > 100) text = text[..100];
        var location = request.Location?.Trim();
        if (location?.Length > 80) location = location[..80];
        var (items, total) = await startups.SearchAsync(new StartupSearch(text, request.Industry, request.Stage, location, request.Sort, page.Skip, page.SafeSize, false), ct);
        return new PagedResult<StartupCardDto>(items.Select(s => new StartupCardDto(s.Id, s.Name, s.Tagline, s.Description, s.Industry, s.Stage, s.Location,
            s.VerificationStatus == VerificationStatus.Verified && !s.IsActiveVerifiedAt(clock.UtcNow) ? VerificationStatus.Expired : s.VerificationStatus, s.ViewCount, s.ColorIndex, s.LogoMediaId is null ? null : UrlRewrite.Media(s.LogoMediaId), s.CoverMediaId is int cover ? UrlRewrite.Media(cover) : null)).ToList(),
            total, page.SafePage, page.SafeSize);
    }

    public async Task<IReadOnlyList<TrendingStartupDto>> TrendingAsync(CancellationToken ct = default)
    {
        var rows = await startups.ListTrendingAsync(clock.UtcNow.AddDays(-7), 4, ct);
        return rows.Select(r => new TrendingStartupDto(r.Startup.Id, r.Startup.Name, r.Startup.Industry, r.Startup.Location,
            r.Startup.ColorIndex, r.Startup.LogoMediaId is int logo ? UrlRewrite.Media(logo) : null, r.RecentViews, r.Startup.ViewCount)).ToList();
    }

    public async Task<Result<StartupDetailDto>> GetDetailAsync(Actor actor, int id, string viewerKey, CancellationToken ct = default)
    {
        var s = await startups.GetWithMetricsAsync(id, ct);
        if (s is null || s.IsDeleted || s.IsSuspended || (s.PublicationStatus != PublicationStatus.Published && !(actor.IsFounder && actor.StartupId == id && actor.AccountId == s.OwnerAccountId))) return Guard.NotFound("Startup");

        // FR-120: at most one counted view per viewer per startup every 24 hours.
        var now = clock.UtcNow;
        var isOwner = actor.IsFounder && actor.StartupId == s.Id && actor.AccountId == s.OwnerAccountId;
        if (!isOwner && !await startups.HasViewSinceAsync(s.Id, viewerKey, now - BusinessRules.ProfileViewDedupe, ct))
        {
            await startups.AddViewAsync(new ProfileViewEvent { StartupId = s.Id, ViewerKey = viewerKey, ViewedAtUtc = now }, ct);
            s.ViewCount++;
            await uow.SaveChangesAsync(ct);
        }

        var investor = actor.IsInvestor ? await investors.GetByIdAsync(actor.InvestorId!.Value, ct) : null;
        var verifiedInvestor = investor?.IsActiveVerifiedAt(clock.UtcNow) == true;
        var connection = investor is null ? null : await connections.GetConnectionAsync(s.Id, investor.Id, ct);
        var isConnected = connection is not null;
        var canSeeRestricted = isOwner || verifiedInvestor;       // FR-027
        var canSeeContact = isOwner || isConnected;               // FR-041
        var founder = await accounts.GetByIdAsync(s.OwnerAccountId, ct);
        var owner = canSeeContact ? founder : null;
        var founderProfile = await profiles.GetForAccountAsync(s.OwnerAccountId, ct);
        var ownerProfile = canSeeContact ? founderProfile : null;
        var cards = new List<Profiles.TeamCard>();
        if (founder is { IsSuspended: false, DeletedAtUtc: null })
            cards.Add(FounderProfilePresentation.Card(founder, s, founderProfile, now));
        var members = (await team.ListForStartupAsync(id, true, ct)).Where(t => isOwner || TeamProfilePresentation.IsListed(t, now)).ToList();
        var memberProfiles = await profiles.ForTeamMembersAsync(members.Select(t => t.Id).ToArray(), ct);
        foreach (var member in members)
        {
            var card = TeamProfilePresentation.Card(member, memberProfiles.GetValueOrDefault(member.Id), s.Name);
            if (isOwner)
            {
                var isPublic = s.PublicationStatus == PublicationStatus.Published && TeamProfilePresentation.IsListed(member, now);
                var status = isPublic ? "Public" : TeamProfilePresentation.ListingStatus(member, now);
                if (!isPublic && status == "Ready for public listing") status = "Startup is not published";
                card = card with { ListingControls = new(member.ShowOnStartupPage, isPublic, status) };
            }
            cards.Add(card);
        }
        var pending = investor is null ? null : await connections.GetPendingForPairAsync(s.Id, investor.Id, ct);
        var canInvite = verifiedInvestor && investor!.HasCurrentAffiliation && investor.NoFeePledgeAcceptedAtUtc != null && s.IsActiveVerifiedAt(now) && !isConnected && pending is null
            && await connections.GetBlockAsync(s.Id, investor!.Id, ct) is null
            && await connections.GetActiveCooldownAsync(s.Id, investor.Id, RequestType.Invitation, now, ct) is null;

        return Result.Success(new StartupDetailDto(s.Id, s.Name, s.Tagline, s.Description, s.Industry, s.Stage, s.Location, s.FoundingYear,
            s.BusinessModel, s.Website, s.Tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            s.VerificationStatus == VerificationStatus.Verified && !s.IsActiveVerifiedAt(now) ? VerificationStatus.Expired : s.VerificationStatus, s.VerifiedUntilUtc,
            s.ViewCount, s.ColorIndex,
            canSeeRestricted ? s.FundingGoalBdt : null,
            s.Metrics.Select(m => (m.Name, m.Value)).ToList(),
            owner is null ? null : owner.PublicName ?? "Founder", owner?.Email, owner?.HideContactPhone == false ? owner.Phone : null, isOwner, isConnected, canInvite,
            s.LogoMediaId is null ? null : UrlRewrite.Media(s.LogoMediaId), s.CoverMediaId is null ? null : UrlRewrite.Media(s.CoverMediaId),
            ownerProfile?.PhotoMediaId is int photo ? UrlRewrite.Media(photo) : null,
            ownerProfile?.LogoMediaId is int personalLogo ? UrlRewrite.Media(personalLogo) : null,
            pending?.Type == RequestType.Pitch ? pending.Id : null, pending?.Type == RequestType.Invitation, founder?.PublicName, cards,
            owner?.Phone is { } phone && phone == owner.VerifiedPhone, s.Country, s.City, s.ProductStage, s.PublicationStatus, s.IsRaising, s.LegalStructure,
            s.Metrics.Select(m => new StartupMetricDto(m.Id, m.Name, m.Value, m.Period, m.UpdatedAtUtc ?? m.CreatedAtUtc)).ToList(), await evidence.BusinessStatusAsync(s.Id, ct), connection?.ConversationId));
    }

    /// <summary>FR-020: ordinary edits keep verification; legal identity changes require a fresh business review.</summary>
    public async Task<Result> UpdateProfileAsync(Actor actor, UpdateStartupRequest request, CancellationToken ct = default)
    {
        if (!actor.IsFounder || actor.StartupId is null) return Result.Failure(Guard.Forbidden("Only the Main Startup Owner can edit the profile."));
        if (await Guard.ValidateAsync(validator, request, ct) is { } invalid) return Result.Failure(invalid);
        var s = await startups.GetByIdAsync(actor.StartupId.Value, ct);
        if (s is null) return Result.Failure(Guard.NotFound("Startup"));
        if (s.OwnerAccountId != actor.AccountId) return Result.Failure(Guard.Forbidden());
        var previousStructure = s.LegalStructure;
        var previousCountry = s.Country;
        var publication = request.PublicationStatus ?? s.PublicationStatus;
        if (publication == PublicationStatus.Published && (string.IsNullOrWhiteSpace(request.Tagline) || string.IsNullOrWhiteSpace(request.Description) || string.IsNullOrWhiteSpace(request.Industry) || string.IsNullOrWhiteSpace(request.Country ?? s.Country) || string.IsNullOrWhiteSpace(request.City ?? s.City) || (request.ProductStage ?? s.ProductStage) is null))
            return Result.Failure(ErrorCodes.Validation, "Add a tagline, description, industry, product stage, city and country before publishing.");
        s.Country = request.Country?.Trim() ?? s.Country;
        s.City = request.City?.Trim() ?? s.City;
        s.ProductStage = request.ProductStage ?? s.ProductStage;
        s.IsRaising = request.IsRaising;
        s.LegalStructure = request.LegalStructure;
        var normalized = request.Name.Trim().ToUpperInvariant();
        var legalChange = normalized != s.NormalizedLegalName;
        if (legalChange && await startups.LegalNameExistsAsync(normalized, s.Id, ct))
            return Result.Failure(ErrorCodes.Conflict, "Another startup is registered with this legal name. It will be reviewed manually.");

        s.Tagline = request.Tagline?.Trim() ?? ""; s.Description = request.Description?.Trim() ?? ""; s.Industry = request.Industry?.Trim() ?? ""; s.Stage = request.Stage;
        s.Location = !string.IsNullOrWhiteSpace(s.City) && !string.IsNullOrWhiteSpace(s.Country) ? $"{s.City}, {s.Country}" : (request.Location?.Trim() ?? ""); s.FoundingYear = request.FoundingYear ?? 0; s.BusinessModel = request.BusinessModel?.Trim();
        s.Website = request.Website?.Trim(); s.Tags = request.Tags?.Trim() ?? ""; s.FundingGoalBdt = request.FundingGoalBdt;

        if (legalChange) { s.Name = request.Name.Trim(); s.NormalizedLegalName = normalized; }
        if (legalChange || previousStructure != s.LegalStructure || !string.Equals(previousCountry.Trim(), s.Country.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            await evidence.InvalidateBusinessIdentityAsync(s.Id, ct);
            await activity.AuditAsync(actor, "Business evidence requires recheck", $"startup:{s.Id}", "Legal name, structure or country changed; identity verification is unchanged.", ct: ct);
        }
        if (s.PublicationStatus != publication)
        {
            if (publication != PublicationStatus.Published) await promotions.PauseForStartupAsync(s.Id, "startup page is private", ct);
            s.PublicationStatus = publication;
            if (publication == PublicationStatus.Published) await promotions.ResumeForStartupAsync(s.Id, ct);
        }
        await uow.SaveChangesAsync(ct);
        await evidence.EnsureChecklistAsync(actor, s.Id, ct);
        return Result.Success("Profile saved. Legal name, structure or country changes require business-document rechecks; founder identity verification is separate.");
    }

    public async Task<Result> SaveMetricAsync(Actor actor, int? id, string name, string value, DateOnly period, bool remove, CancellationToken ct)
    {
        if (!actor.IsFounder || actor.StartupId is not int sid) return Result.Failure(Guard.Forbidden());
        var startup = await startups.GetWithMetricsAsync(sid, ct);
        if (startup is null || startup.OwnerAccountId != actor.AccountId) return Result.Failure(Guard.Forbidden());
        var metric = id.HasValue ? startup.Metrics.SingleOrDefault(m => m.Id == id) : null;
        if (id.HasValue && metric is null) return Result.Failure(Guard.NotFound("Metric"));
        if (remove)
        {
            if (metric is null) return Result.Failure(Guard.NotFound("Metric"));
            startup.Metrics.Remove(metric);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || string.IsNullOrWhiteSpace(value) || value.Length > 80 ||
                period == default || period > DhakaTime.ToDhakaDate(clock.UtcNow))
                return Result.Failure(ErrorCodes.Validation, "Enter a name, value and reporting month up to the current month (80 characters per field).");
            if (metric is null)
            {
                if (startup.Metrics.Count >= 60) return Result.Failure(ErrorCodes.Validation, "Keep up to 60 metrics.");
                metric = new Entities.Startups.StartupMetric();
                startup.Metrics.Add(metric);
            }
            metric.Name = name.Trim();
            metric.Value = value.Trim();
            metric.Period = new DateOnly(period.Year, period.Month, 1);
        }
        await uow.SaveChangesAsync(ct);
        return Result.Success(remove ? "Metric removed." : "Public founder-reported metric saved.");
    }

    /// <summary>FR-149–152: suspension cancels pending requests, disables chats, pauses promotions, preserves wallet/history.</summary>
    public async Task<Result> SuspendAsync(Actor moderator, int startupId, string reason, CancellationToken ct = default)
    {
        if (!moderator.IsAdmin(AdminRole.Moderator)) return Result.Failure(Guard.Forbidden());
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length is < 5 or > 500) return Result.Failure(ErrorCodes.Validation, "Enter a policy finding of 5–500 characters.");
        var s = await startups.GetByIdAsync(startupId, ct);
        if (s is null) return Result.Failure(Guard.NotFound("Startup"));
        await promotions.PauseForStartupAsync(s.Id, "account suspended", ct);
        s.IsSuspended = true;
        var cancelled = 0;
        foreach (var r in await connections.ListPendingForStartupAsync(s.Id, ct)) { r.Status = RequestStatus.Cancelled; r.DecidedAtUtc = clock.UtcNow; r.DecisionNote = "account suspended"; cancelled++; }
        await activity.AuditAsync(moderator, "Suspended startup account", $"startup:{s.Id}", reason.Trim(), ct: ct);
        await uow.SaveChangesAsync(ct);
        return Result.Success($"{s.Name} suspended: {cancelled} pending request(s) cancelled, chats disabled, promotions paused.");
    }

    public async Task<Result> LiftSuspensionAsync(Actor moderator, int startupId, string reason, CancellationToken ct = default)
    {
        if (!moderator.IsAdmin(AdminRole.Moderator)) return Result.Failure(Guard.Forbidden());
        var s = await startups.GetByIdAsync(startupId, ct);
        if (s is null) return Result.Failure(Guard.NotFound("Startup"));
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length is < 5 or > 500) return Result.Failure(ErrorCodes.Validation, "Enter a reason of 5–500 characters.");
        s.IsSuspended = false;
        if (s.IsActiveVerifiedAt(clock.UtcNow)) await promotions.ResumeForStartupAsync(s.Id, ct);
        await activity.AuditAsync(moderator, "Lifted suspension", $"startup:{s.Id}", reason.Trim(), ct: ct);
        await uow.SaveChangesAsync(ct);
        return Result.Success("Suspension lifted.");
    }
}

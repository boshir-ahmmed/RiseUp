using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Facade.Common;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Investors;

public sealed class InvestorFacade(IInvestorRepository investors, IStartupRepository startups, IUserAccountRepository accounts,
    IConnectionRepository connections, IPitchRepository pitches, IUnitOfWork uow, IProfileRepository profiles, RiseUp.Framework.Time.IClock clock) : IInvestorFacade
{
    /// <summary>FR-039/040: ticket ranges only for verified startups (or the investor themself).</summary>
    private async Task<bool> CanSeeRangeAsync(Actor actor, int investorId, CancellationToken ct)
    {
        if (actor.IsInvestor && actor.InvestorId == investorId) return true;
        if (!actor.IsFounder || actor.StartupId is null) return false;
        return (await startups.GetByIdAsync(actor.StartupId.Value, ct))?.IsActiveVerifiedAt(clock.UtcNow) == true;
    }

    public Task<IReadOnlyList<InvestorCardDto>> ListAsync(Actor actor, CancellationToken ct = default) =>
        SearchAsync(actor, null, 200, ct);

    public async Task<IReadOnlyList<InvestorCardDto>> SearchAsync(Actor actor, string? query, int take, CancellationToken ct)
    {
        var list = await investors.SearchActiveVerifiedAsync(query, Math.Clamp(take, 1, 200), ct);
        var verifiedStartup = actor.IsFounder && actor.StartupId is int sid && (await startups.GetByIdAsync(sid, ct))?.IsActiveVerifiedAt(clock.UtcNow) == true;
        var photos = await profiles.PhotoIdsForAccountsAsync(list.Select(i => i.AccountId).ToList(), ct);
        return list.Select(i => ToCard(i, verifiedStartup || (actor.IsInvestor && actor.InvestorId == i.Id)) with { PhotoUrl = photos.TryGetValue(i.AccountId, out var ph) ? UrlRewrite.Media(ph) : null }).ToList();
    }

    public async Task<Result<InvestorDetailDto>> GetDetailAsync(Actor actor, int id, CancellationToken ct = default)
    {
        var i = await investors.GetWithClaimsAsync(id, ct);
        var self = actor.IsInvestor && actor.InvestorId == id;
        if (i is null || i.IsDeleted || i.IsSuspended || (!self && !i.IsActiveVerifiedAt(clock.UtcNow))) return Guard.NotFound("Investor");
        var connection = actor.IsFounder && actor.StartupId is int sid ? await connections.GetConnectionAsync(sid, id, ct) : null;
        var connected = connection is not null;
        var account = connected || self ? await accounts.GetByIdAsync(i.AccountId, ct) : null;
        var sender = actor.IsFounder && actor.StartupId is int startupId ? await startups.GetByIdAsync(startupId, ct) : null;
        var canDraft = actor.StartupId is int s2 && !connected && i.ReceivePitches && i.CanAcceptPitches && sender?.IsActiveVerifiedAt(clock.UtcNow) == true
                       && await connections.GetPendingForPairAsync(s2, id, ct) is null
                       && await connections.GetBlockAsync(s2, id, ct) is null
                       && await connections.GetActiveCooldownAsync(s2, id, RequestType.Pitch, clock.UtcNow, ct) is null;
        var prof = await profiles.GetForAccountAsync(i.AccountId, ct);
        var card = ToCard(i, await CanSeeRangeAsync(actor, id, ct)) with { PhotoUrl = prof?.PhotoMediaId is null ? null : UrlRewrite.Media(prof.PhotoMediaId), LogoUrl = prof?.LogoMediaId is int logo ? UrlRewrite.Media(logo) : null, CoverUrl = prof?.CoverMediaId is null ? null : UrlRewrite.Media(prof.CoverMediaId), Headline = string.IsNullOrWhiteSpace(prof?.Headline) ? null : (self ? prof!.Headline : null) };
        return Result.Success(new InvestorDetailDto(card,
            i.Claims.Where(c => c.IsConfirmed && c.CompanyPublicationApprovedAtUtc != null).Select(c => (c.StartupName, c.Year, c.Round, c.IsConfirmed)).ToList(),
            account?.Email, account?.HideContactPhone == false ? account.Phone : null, self, connected, canDraft && sender?.PublicationStatus == PublicationStatus.Published,
            i.VerificationStatus == VerificationStatus.Verified && !i.IsActiveVerifiedAt(clock.UtcNow) ? VerificationStatus.Expired : i.VerificationStatus, connection?.ConversationId, canDraft));
    }

    public async Task<Result<InvestorProfilePageDto>> GetProfilePageAsync(Actor actor, int id, CancellationToken ct)
    {
        var detail = await GetDetailAsync(actor, id, ct);
        if (detail.IsFailure) return detail.Error;
        var card = detail.Value!.Card;
        StartupFitDto? fit = null;
        InvestorRequestDto? request = null;
        if (actor.IsFounder && actor.StartupId is int sid)
        {
            var startup = await startups.GetByIdAsync(sid, ct);
            if (startup is not null)
                fit = new(startup.Name, startup.Industry, startup.Stage,
                    card.AnyIndustry || card.Industries.Contains(startup.Industry, StringComparer.OrdinalIgnoreCase), card.AnyStage || card.Stages.Contains(startup.Stage),
                    card.TicketMaxBdt > 0 && startup.FundingGoalBdt > 0 ? startup.FundingGoalBdt : null);
            var latest = await connections.GetLatestForPairAsync(sid, id, ct);
            if (latest is not null)
            {
                var status = latest.Status == RequestStatus.Pending && latest.ExpiresAtUtc <= clock.UtcNow ? RequestStatus.Expired : latest.Status;
                var opened = latest.Type == RequestType.Pitch ? (await pitches.GetEngagementAsync(latest.Id, ct))?.OpenedAtUtc : null;
                var unanswered = 0;
                var needsInfo = false;
                if (latest.Type == RequestType.Pitch && status == RequestStatus.Pending)
                {
                    unanswered = (await pitches.CountQuestionsAsync([latest.Id], ct)).GetValueOrDefault(latest.Id).Unanswered;
                    needsInfo = (await pitches.ListPitchesAwaitingInfoAsync([latest.Id], ct)).Count > 0;
                }
                request = new(latest.Id, latest.Type, status, latest.SentAtUtc, latest.ExpiresAtUtc, opened, unanswered, needsInfo);
            }
        }
        var activity = new Entities.Investors.PitchActivity(0, 0, null);
        var related = (await investors.ListActiveVerifiedAsync(500, ct)).Where(i => i.Id != id)
            .Select(i => new { Investor = i, Sectors = i.Industries.Intersect(card.Industries, StringComparer.OrdinalIgnoreCase).ToArray(),
                Stages = i.Stages.Intersect(card.Stages).ToArray() })
            .Where(x => x.Sectors.Length + x.Stages.Length > 0)
            .OrderByDescending(x => x.Sectors.Length).ThenByDescending(x => x.Stages.Length)
            .ThenBy(x => x.Investor.DisplayName).ThenBy(x => x.Investor.Id).Take(3).ToList();
        var photos = await profiles.PhotoIdsForAccountsAsync(related.Select(x => x.Investor.AccountId).ToArray(), ct);
        var similar = related.Select(x => new RelatedInvestorDto(x.Investor.Id, x.Investor.DisplayName, x.Investor.PublicAffiliation,
            photos.TryGetValue(x.Investor.AccountId, out var photo) ? UrlRewrite.Media(photo) : null,
            x.Investor.ColorIndex, x.Sectors, x.Stages)).ToList();
        return Result.Success(new InvestorProfilePageDto(detail.Value, activity, fit, request, similar));
    }

    public async Task<Result> UpdatePreferencesAsync(Actor actor, InvestmentPreferences preferences, CancellationToken ct)
    {
        if (!actor.IsInvestor || actor.InvestorId is not int id) return Result.Failure(Guard.Forbidden());
        var investor = await investors.GetByIdAsync(id, ct);
        if (investor is null || investor.IsDeleted || investor.IsSuspended) return Result.Failure(Guard.NotFound("Investor"));
        var sectors = string.Join(",", (preferences.Sectors ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase));
        var stages = preferences.Stages ?? [];
        var thesis = preferences.Thesis?.Trim() ?? "";
        if (thesis.Length > 1000 || sectors.Length > 400 || stages.Any(s => !Enum.IsDefined(s)))
            return Result.Failure(ErrorCodes.Validation, "Review the thesis, sectors and stages.");
        var min = preferences.MinimumBdt ?? 0;
        var max = preferences.MaximumBdt ?? 0;
        if (min < 0 || max < min || max > 9_999_999_999_999_999.99m
            || decimal.Round(min, 2) != min || decimal.Round(max, 2) != max)
            return Result.Failure(ErrorCodes.Validation, "Enter a valid BDT range with up to two decimal places. The maximum must cover the minimum.");
        if (preferences.InvestorType?.Length > 60) return Result.Failure(ErrorCodes.Validation, "Investor type must be at most 60 characters.");
        investor.InvestorType = preferences.InvestorType?.Trim() ?? investor.InvestorType;
        investor.AnyIndustry = preferences.AnyIndustry;
        investor.AnyStage = preferences.AnyStage;
        if (preferences.AcceptNoFeePledge && investor.NoFeePledgeAcceptedAtUtc is null) investor.NoFeePledgeAcceptedAtUtc = clock.UtcNow;
        investor.Bio = thesis;
        investor.PreferredIndustries = sectors;
        investor.PreferredStages = string.Join(",", stages.Distinct().Order());
        investor.TicketMinBdt = min;
        investor.TicketMaxBdt = max;
        if (!investor.CanAcceptPitches) investor.ReceivePitches = false;
        await uow.SaveChangesAsync(ct);
        return Result.Success("Investment preferences saved.");
    }

    /// <summary>FR-068/069: OFF blocks new pitches only; pending pitches and chats are unaffected.</summary>
    public async Task<Result> SetReceivePitchesAsync(Actor actor, bool receive, CancellationToken ct = default)
    {
        if (!actor.IsInvestor) return Result.Failure(Guard.Forbidden());
        var i = await investors.GetByIdAsync(actor.InvestorId!.Value, ct);
        if (i is null) return Result.Failure(Guard.NotFound("Investor"));
        if (receive && (!i.IsActiveVerifiedAt(clock.UtcNow) || !i.CanAcceptPitches))
            return Result.Failure(ErrorCodes.Validation, "Complete identity and affiliation verification, choose investor type, stages and industries, and accept the no-fee pledge before accepting pitches.");
        i.ReceivePitches = receive;
        await uow.SaveChangesAsync(ct);
        return Result.Success($"Receive Pitches turned {(receive ? "ON" : "OFF")}. Pending pitches and chats are unaffected.");
    }

    private static InvestorCardDto ToCard(Entities.Investors.InvestorProfile i, bool showRange) =>
        new(i.Id, i.DisplayName, i.PublicAffiliation, i.InvestorType, i.Industries.ToList(), i.Stages.ToList(), i.Location, i.Bio, i.ReceivePitches && i.CanAcceptPitches,
            showRange ? i.TicketMinBdt : null, showRange ? i.TicketMaxBdt : null, i.ColorIndex, AnyIndustry: i.AnyIndustry, AnyStage: i.AnyStage, NoFeePledgeAccepted: i.NoFeePledgeAcceptedAtUtc.HasValue);
}

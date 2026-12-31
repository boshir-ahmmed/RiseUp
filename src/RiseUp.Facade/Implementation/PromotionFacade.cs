using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Promotions;
using RiseUp.Entities.Wallets;
using RiseUp.Entities.Startups;
using RiseUp.Framework.Constants;
using RiseUp.Facade.Common;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.Promotions;

public sealed class PromotionFacade(IPromotionRepository promotions, IPostRepository posts, IStartupRepository startups,
    IWalletRepository wallets, IPaymentRepository payments, IUnitOfWork uow, IClock clock) : IPromotionFacade
{
    public async Task<IReadOnlyList<(int Days, int Cost)>> ListPackagesAsync(CancellationToken ct = default) =>
        (await payments.ListPromotionPackagesAsync(ct)).Where(p => BusinessRules.PromotionDays.Contains(p.Days) && p.CostPurchasedTokens > 0).Select(p => (p.Days, p.CostPurchasedTokens)).ToList();

    public Task<Result<int>> PurchaseAsync(Actor actor, int postId, int days, CancellationToken ct = default) =>
        PurchaseCoreAsync(actor, postId, days, null, Guid.NewGuid(), ct);

    public Task<Result<int>> PurchaseAsync(Actor actor, int postId, int days, int quotedCost, Guid requestId, CancellationToken ct) =>
        PurchaseCoreAsync(actor, postId, days, quotedCost, requestId, ct);

    private async Task<Result<int>> PurchaseCoreAsync(Actor actor, int postId, int days, int? quotedCost, Guid requestId, CancellationToken ct)
    {
        try { return await BuyAsync(actor, postId, days, quotedCost, requestId, ct); }
        catch (PersistenceConflictException)
        {
            return new Error(ErrorCodes.Conflict, "The campaign or wallet changed. Refresh your promotions before retrying.");
        }
    }

    private async Task<Result<int>> BuyAsync(Actor actor, int postId, int days, int? quotedCost, Guid requestId, CancellationToken ct)
    {
        if (!actor.IsFounder || actor.StartupId is null) return Guard.Forbidden("Only the Main Startup Owner can buy promotions.");
        await using var tx = await uow.BeginTransactionAsync(ct);
        var startup = (await startups.GetManyAsync([actor.StartupId.Value], ct)).SingleOrDefault();
        if (startup is null || startup.OwnerAccountId != actor.AccountId) return Guard.Forbidden();
        if (!startup.IsActiveVerifiedAt(clock.UtcNow)) return new Error(ErrorCodes.NotVerified, "Only verified startups can promote posts.");
        if (startup.PublicationStatus != PublicationStatus.Published) return new Error(ErrorCodes.Validation, "Publish your startup page before promoting a post. No credits were charged.");
        var post = await posts.ForUpdateAsync(postId, ct);
        if (post is null || post.StartupId != startup.Id || !post.IsLive) return Guard.NotFound("Approved post");
        var package = (await payments.ListPromotionPackagesAsync(ct)).FirstOrDefault(p => p.Days == days);
        if (package is null || !BusinessRules.PromotionDays.Contains(days) || package.CostPurchasedTokens <= 0 || requestId == Guid.Empty) return new Error(ErrorCodes.Validation, "Choose a 1, 3 or 7-day package.");
        if (quotedCost is int quote && quote != package.CostPurchasedTokens)
            return new Error(ErrorCodes.Conflict, "The price changed. Refresh the packages and confirm the new cost.");
        var wallet = await wallets.GetForDebitAsync(startup.Id, ct);
        var key = $"promo:{postId}:{requestId:N}";
        if (await wallets.LedgerKeyExistsAsync(key, ct))
            return new Error(ErrorCodes.Conflict, "This purchase was already processed. Check your campaigns.");
        if (await promotions.GetOpenForPostAsync(postId, ct) is { } previous)
        {
            if (previous.Status == PromotionStatus.Paused || previous.IsRunningAt(clock.UtcNow))
                return new Error(ErrorCodes.AlreadyPromoted, "This post already has a promotion.");
            // Release the filtered unique index before inserting a renewal in this transaction.
            Advance(previous, startup, clock.UtcNow);
            await uow.SaveChangesAsync(ct);
        }

        // FR-126: promotions are payable from Purchased credits only — Welcome credits are never touched.
        if (wallet is null || wallet.PurchasedBalance < package.CostPurchasedTokens)
            return new Error(ErrorCodes.InsufficientPurchasedTokens, $"Promotions need {package.CostPurchasedTokens} purchased credits. Welcome credits can't be used for promotions.");
        var now = clock.UtcNow;
        if (!startup.IsActiveVerifiedAt(now)) return new Error(ErrorCodes.NotVerified, "Verification expired before purchase.");
        wallet.PurchasedBalance -= package.CostPurchasedTokens;
        var promotion = new Promotion
        {
            PostId = post.Id, StartupId = startup.Id, Days = days, CostTokens = package.CostPurchasedTokens,
            RemainingSeconds = (long)TimeSpan.FromDays(days).TotalSeconds, Status = PromotionStatus.Active, StartedAtUtc = now, LastTickUtc = now,
        };
        await promotions.AddAsync(promotion, ct);
        await wallets.AddLedgerAsync(new TokenLedgerEntry
        {
            StartupId = startup.Id, Description = $"Promotion · {days} day{(days > 1 ? "s" : "")}", Bucket = TokenBucket.Purchased,
            Amount = -package.CostPurchasedTokens, Reference = $"post:{post.Id}", IdempotencyKey = key, ActorAccountId = actor.AccountId,
        }, ct);
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success(promotion.Id, $"Promotion active for {days} day(s). {package.CostPurchasedTokens} purchased credits debited.");
    }

    public async Task<IReadOnlyList<PromotionDto>> ListForStartupAsync(Actor actor, CancellationToken ct = default)
    {
        if (!actor.IsFounder || actor.StartupId is null) return [];
        var startup = (await startups.GetManyAsync([actor.StartupId.Value], ct)).SingleOrDefault();
        if (startup is null || startup.IsDeleted || startup.OwnerAccountId != actor.AccountId) return [];
        var list = await promotions.ListForStartupAsync(actor.StartupId.Value, ct);
        if (list.Count == 0) return [];
        // Keep campaign history even when a publication is no longer in the owner's library.
        var publications = (await posts.ListByStartupAsync(startup.Id, false, ct)).ToDictionary(post => post.Id);
        var result = new List<PromotionDto>();
        var now = clock.UtcNow;
        foreach (var p in list)
        {
            publications.TryGetValue(p.PostId, out var post);
            var state = Effective(p, startup, now);
            var reel = post?.Category == PostCategory.Reel;
            var title = post is { IsLive: true } ? post.LiveTitle! : reel ? "Removed reel" : "Removed post";
            result.Add(new PromotionDto(p.Id, p.PostId, title, p.Days, p.CostTokens, state.Status,
                TimeSpan.FromSeconds(state.Seconds), state.Reason, p.Impressions, p.Clicks, p.Engagements, p.FallbackImpressions,
                p.StartedAtUtc, reel, post is not { IsLive: true }));
        }
        return result;
    }

    private static (PromotionStatus Status, long Seconds, string? Reason) Effective(Promotion p, Startup? startup, DateTime now)
    {
        if (p.Status != PromotionStatus.Active) return (p.Status, p.RemainingSeconds, p.PauseReason);
        var cutoff = startup?.VerifiedUntilUtc is DateTime expiry && expiry < now ? expiry : now;
        var elapsed = Math.Max(0, (cutoff - p.LastTickUtc).Ticks / TimeSpan.TicksPerSecond);
        var left = Math.Max(0, p.RemainingSeconds - elapsed);
        if (left == 0) return (PromotionStatus.Completed, 0, null);
        if (startup is null || !startup.IsActiveVerifiedAt(now) || startup.PublicationStatus != PublicationStatus.Published)
            return (PromotionStatus.Paused, left, startup?.IsSuspended == true ? "account suspended" :
                startup?.PublicationStatus != PublicationStatus.Published ? "startup page is private" : "verification lapsed");
        return (PromotionStatus.Active, left, null);
    }

    private static void Advance(Promotion p, Startup? startup, DateTime now)
    {
        var state = Effective(p, startup, now);
        // Carry fractions of a second into the next tick.
        p.LastTickUtc = state.Status == PromotionStatus.Active ? p.LastTickUtc.AddSeconds(p.RemainingSeconds - state.Seconds) : now;
        (p.Status, p.RemainingSeconds, p.PauseReason) = state;
    }

    public async Task<int> RunClockAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var active = await promotions.ListByStatusAsync(PromotionStatus.Active, ct);
        var owners = (await startups.GetManyAsync(active.Select(p => p.StartupId).Distinct().ToList(), ct)).ToDictionary(s => s.Id);
        foreach (var p in active) Advance(p, owners.GetValueOrDefault(p.StartupId), now);
        await uow.SaveChangesAsync(ct);
        return active.Count;
    }

    public async Task PauseForStartupAsync(int startupId, string reason, CancellationToken ct = default)
    {
        var startup = await startups.GetByIdAsync(startupId, ct);
        var now = clock.UtcNow;
        foreach (var p in await promotions.ListForStartupAsync(startupId, ct))
        {
            if (p.Status != PromotionStatus.Active) continue;
            Advance(p, startup, now);
            if (p.Status == PromotionStatus.Completed) continue;
            p.Status = PromotionStatus.Paused;
            p.PauseReason = reason;
            p.LastTickUtc = now;
        }
    }

    public async Task ResumeForStartupAsync(int startupId, CancellationToken ct = default)
    {
        var startup = await startups.GetByIdAsync(startupId, ct);
        if (startup is null || !startup.IsActiveVerifiedAt(clock.UtcNow) || startup.PublicationStatus != PublicationStatus.Published) return;
        foreach (var p in await promotions.ListForStartupAsync(startupId, ct))
            if (p.Status == PromotionStatus.Paused && p.RemainingSeconds > 0) { p.Status = PromotionStatus.Active; p.PauseReason = null; p.LastTickUtc = clock.UtcNow; }
    }

    public async Task EndAllForStartupAsync(int startupId, CancellationToken ct = default)
    {
        foreach (var p in await promotions.ListForStartupAsync(startupId, ct))
            if (p.Status != PromotionStatus.Completed) { p.Status = PromotionStatus.Completed; p.RemainingSeconds = 0; }
    }
}

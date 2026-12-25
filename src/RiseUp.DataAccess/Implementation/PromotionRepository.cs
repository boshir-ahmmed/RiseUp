using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Conversations;
using RiseUp.Entities.Governance;
using RiseUp.Entities.Identity;
using RiseUp.Entities.Investors;
using RiseUp.Entities.Payments;
using RiseUp.Entities.Promotions;
using RiseUp.Entities.Social;
using RiseUp.Entities.Startups;
using RiseUp.Entities.Verification;
using RiseUp.Entities.Wallets;

namespace RiseUp.DataAccess.Repositories;

internal static class PromotionQueries
{
    // The background clock may be delayed. Apply the same cutoff to ranking, labels and counts.
    internal static IQueryable<Promotion> RunningPromotions(this RiseUpDbContext db, DateTime now) =>
        db.Promotions.Where(p => p.Status == PromotionStatus.Active && p.LastTickUtc.AddSeconds(p.RemainingSeconds) > now &&
            db.Startups.Any(s => s.Id == p.StartupId && !s.IsSuspended && !s.IsDeleted &&
                s.PublicationStatus == PublicationStatus.Published && s.VerificationStatus == VerificationStatus.Verified &&
                s.VerifiedUntilUtc > now) &&
            db.Posts.Any(post => post.Id == p.PostId && post.StartupId == p.StartupId && !post.IsHidden && post.LiveTitle != null));
}

public sealed class PromotionRepository(RiseUpDbContext db, RiseUp.Framework.Time.IClock clock) : Repository<Promotion>(db), IPromotionRepository
{
    public Task<Dictionary<int, int>> ActiveIdsByPostAsync(IReadOnlyCollection<int> postIds, CancellationToken ct) =>
        Db.RunningPromotions(clock.UtcNow).Where(p => postIds.Contains(p.PostId)).ToDictionaryAsync(p => p.PostId, p => p.Id, ct);

    public Task RecordImpressionsAsync(IReadOnlyCollection<int> promotionIds, bool fallback, CancellationToken ct) =>
        Db.RunningPromotions(clock.UtcNow).Where(p => promotionIds.Contains(p.Id)).ExecuteUpdateAsync(update => update
            .SetProperty(p => p.Impressions, p => p.Impressions + 1)
            .SetProperty(p => p.FallbackImpressions, p => p.FallbackImpressions + (fallback ? 1 : 0)), ct);

    public Task<Promotion?> GetRunningForPostAsync(int postId, CancellationToken ct) =>
        Db.RunningPromotions(clock.UtcNow).FirstOrDefaultAsync(p => p.PostId == postId, ct);

    public Task<Promotion?> GetOpenForPostAsync(int postId, CancellationToken ct = default) =>
        Set.FirstOrDefaultAsync(p => p.PostId == postId && p.Status != PromotionStatus.Completed, ct);
    public async Task<IReadOnlyList<Promotion>> ListByStatusAsync(PromotionStatus status, CancellationToken ct = default) =>
        await Set.Where(p => p.Status == status).ToListAsync(ct);
    public async Task<IReadOnlyList<Promotion>> ListForStartupAsync(int startupId, CancellationToken ct = default) =>
        await Set.Where(p => p.StartupId == startupId).OrderByDescending(p => p.StartedAtUtc).ToListAsync(ct);
}

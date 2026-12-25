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

public sealed class PostRepository(RiseUpDbContext db, RiseUp.Framework.Time.IClock clock) : Repository<StartupPost>(db), IPostRepository
{
    public Task<StartupPost?> SnapshotAsync(int id, CancellationToken ct) =>
        Set.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct);

    // Lock only during the write. The composer may already track a draft from an earlier save.
    public async Task<StartupPost?> ForUpdateAsync(int id, CancellationToken ct)
    {
        var query = Db.Database.IsSqlServer()
            ? Set.FromSql($"SELECT * FROM [Posts] WITH (UPDLOCK) WHERE [Id] = {id}")
            : Set.Where(p => p.Id == id);
        var current = await query.AsNoTracking().SingleOrDefaultAsync(ct);
        if (current is null) return null;
        var previous = Set.Local.FirstOrDefault(p => p.Id == id);
        if (previous is not null) Db.Entry(previous).State = EntityState.Detached;
        Set.Attach(current);
        return current;
    }

    private IQueryable<StartupPost> Live => Set.Where(p => p.LiveTitle != null && !p.IsHidden &&
        (Db.Startups.Any(s => s.Id == p.StartupId && !s.IsDeleted && !s.IsSuspended && s.PublicationStatus == PublicationStatus.Published) ||
         Db.InvestorProfiles.Any(i => i.Id == p.InvestorId && !i.IsDeleted && !i.IsSuspended &&
             i.VerificationStatus == VerificationStatus.Verified && i.VerifiedUntilUtc > clock.UtcNow)));

    public async Task<IReadOnlyList<StartupPost>> ListSavedAsync(int accountId, PostCategory? category, int skip, int take, CancellationToken ct) =>
        await (from bookmark in Db.SavedPosts
               join post in Live.AsNoTracking() on bookmark.PostId equals post.Id
               where bookmark.AccountId == accountId && (category == null || post.Category == category)
               orderby bookmark.Id descending
               select post).Skip(skip).Take(take).ToListAsync(ct);

    public Task<StartupPost?> GetLiveAsync(int id, CancellationToken ct) => Live.FirstOrDefaultAsync(p => p.Id == id, ct);

    public async Task<IReadOnlyList<StartupPost>> ListLiveAsync(PostCategory? category, int take, bool prioritizePromotions, CancellationToken ct = default)
    {
        var live = Live.AsNoTracking().Where(p => category == null || p.Category == category);
        var ordered = prioritizePromotions
            ? live.OrderByDescending(p => Db.Promotions.Any(c => c.PostId == p.Id && c.Status == PromotionStatus.Active && c.LastTickUtc.AddSeconds(c.RemainingSeconds) > clock.UtcNow)).ThenByDescending(p => p.PublishedAtUtc)
            : live.OrderByDescending(p => p.PublishedAtUtc);
        return await ordered.ThenBy(p => p.Id).Take(take).ToListAsync(ct);
    }
    public async Task<IReadOnlyList<StartupPost>> ListByStartupAsync(int startupId, bool liveOnly, CancellationToken ct = default) =>
        await (liveOnly ? Live : Set).AsNoTracking().Where(p => p.StartupId == startupId)
            .OrderByDescending(p => p.PublishedAtUtc ?? p.CreatedAtUtc).ToListAsync(ct);
    public async Task<IReadOnlyList<StartupPost>> ListByInvestorAsync(int investorId, bool liveOnly, CancellationToken ct) =>
        await (liveOnly ? Live : Set).AsNoTracking().Where(p => p.InvestorId == investorId)
            .OrderByDescending(p => p.PublishedAtUtc ?? p.CreatedAtUtc).ToListAsync(ct);
    public Task<PostReaction?> GetReactionAsync(int postId, int accountId, CancellationToken ct = default) =>
        Db.PostReactions.FirstOrDefaultAsync(r => r.PostId == postId && r.ActorAccountId == accountId, ct);
    public async Task AddReactionAsync(PostReaction reaction, CancellationToken ct = default) => await Db.PostReactions.AddAsync(reaction, ct);
    public void RemoveReaction(PostReaction reaction) => Db.PostReactions.Remove(reaction);
    public Task<Dictionary<int, int>> CountReactionsAsync(IReadOnlyCollection<int> postIds, CancellationToken ct = default) =>
        Db.PostReactions.Where(r => postIds.Contains(r.PostId)).GroupBy(r => r.PostId).Select(g => new { g.Key, C = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.C, ct);
    public async Task<HashSet<int>> ReactedPostIdsAsync(int accountId, IReadOnlyCollection<int> postIds, CancellationToken ct = default) =>
        (await Db.PostReactions.Where(r => r.ActorAccountId == accountId && postIds.Contains(r.PostId)).Select(r => r.PostId).ToListAsync(ct)).ToHashSet();
    public async Task<IReadOnlyList<PostComment>> ListCommentsAsync(int postId, int? before, bool preview, CancellationToken ct)
    {
        var thread = Db.PostComments.AsNoTracking().Where(c => c.PostId == postId);
        // Three levels. Keep deleted ancestors only while a live descendant needs them.
        var all = preview ? thread.Where(c => c.DeletedAtUtc == null) :
            thread.Where(c => c.DeletedAtUtc == null || thread.Any(child => child.ParentCommentId == c.Id &&
                (child.DeletedAtUtc == null || thread.Any(reply => reply.ParentCommentId == child.Id && reply.DeletedAtUtc == null))));
        var roots = all.Where(c => c.ParentCommentId == null && (before == null || c.Id < before))
            .OrderByDescending(c => c.Id);
        if (preview) return await roots.Take(2).OrderBy(c => c.Id).ToListAsync(ct);

        // Page roots, then fetch each depth in one query so replies stay with their thread.
        var page = await roots.Take(50).ToListAsync(ct);
        var parents = page.Select(c => c.Id).ToArray();
        for (var depth = 2; depth <= RiseUp.Framework.Constants.BusinessRules.MaxCommentDepth && parents.Length > 0; depth++)
        {
            var children = await all.Where(c => c.ParentCommentId.HasValue && parents.Contains(c.ParentCommentId.Value))
                .OrderBy(c => c.Id).ToListAsync(ct);
            page.AddRange(children);
            parents = children.Select(c => c.Id).ToArray();
        }
        return page;
    }
    public Task<Dictionary<int, int>> CountCommentsAsync(IReadOnlyCollection<int> postIds, CancellationToken ct = default) =>
        Db.PostComments.Where(c => postIds.Contains(c.PostId) && c.DeletedAtUtc == null).GroupBy(c => c.PostId).Select(g => new { g.Key, C = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.C, ct);
    public Task<PostComment?> GetCommentAsync(int id, CancellationToken ct = default) => Db.PostComments.FirstOrDefaultAsync(c => c.Id == id, ct);
    public async Task AddCommentAsync(PostComment comment, CancellationToken ct = default) => await Db.PostComments.AddAsync(comment, ct);
}

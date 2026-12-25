using FluentValidation;
using Microsoft.Extensions.Logging;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Promotions;
using RiseUp.Entities.Social;
using RiseUp.Facade.Common;
using RiseUp.Facade.Discovery;
using RiseUp.Facade.Media;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.Posts;


/// <summary>
/// Posts: AI Model 1 approves/rejects every new or edited post; the last approved revision stays live while an edit
/// is rejected or the model is down (fail closed). Comments/replies are NEVER sent to AI — they are report-moderated (FR-107).
/// </summary>
public sealed class PostFacade(IPostRepository posts, IStartupRepository startups, IInvestorRepository investors, IPromotionRepository promotions,
    MatchRanker ranker, IContentSafetyModel model1, IUnitOfWork uow, IClock clock, IValidator<SubmitPostRequest> validator,
    ILogger<PostFacade> logger, ISavedPostRepository saved, IProfileRepository profiles, MediaIntake intake, NameDirectory names, IMediaRepository media) : IPostFacade
{
    private async Task<bool> IsPublisherAsync(Actor actor, bool requireVerified, CancellationToken ct)
    {
        if (actor.AccountId is not int accountId) return false;
        if (actor.IsFounder && actor.StartupId is int sid)
            return (await startups.GetManyAsync([sid], ct)).SingleOrDefault() is { IsDeleted: false } startup &&
                startup.OwnerAccountId == accountId && (!requireVerified || startup.IsActiveVerifiedAt(clock.UtcNow));
        if (actor.IsInvestor && actor.InvestorId is int iid)
            return (await investors.GetManyAsync([iid], ct)).SingleOrDefault() is { IsDeleted: false } investor &&
                investor.AccountId == accountId && (!requireVerified || investor.IsActiveVerifiedAt(clock.UtcNow));
        return false;
    }

    private Task<bool> CanInteractAsync(Actor actor, CancellationToken ct) => IsPublisherAsync(actor, true, ct);

    private static bool Unchanged(StartupPost current, StartupPost original) =>
        !current.IsHidden && current.StartupId == original.StartupId && current.InvestorId == original.InvestorId &&
        current.Category == original.Category && current.LiveTitle == original.LiveTitle && current.LiveBody == original.LiveBody &&
        current.PendingTitle == original.PendingTitle && current.PendingBody == original.PendingBody &&
        current.PendingState == original.PendingState && current.VideoMediaId == original.VideoMediaId &&
        current.PosterMediaId == original.PosterMediaId;

    private async Task<bool> MediaReadyAsync(StartupPost post, CancellationToken ct)
    {
        if (post.Category == PostCategory.Reel && post.VideoMediaId is null) return false;
        var ids = new[] { post.VideoMediaId, post.PosterMediaId }.OfType<int>().ToArray();
        if (ids.Length == 0) return true;
        var assets = await media.GetManyAsync(ids, ct);
        return assets.Count == ids.Length && assets.All(a => a.ScanStatus == ScanStatus.Clean);
    }

    private static bool Owns(Actor actor, StartupPost post) =>
        (actor.IsFounder && actor.StartupId is int sid && post.StartupId == sid) ||
        (actor.IsInvestor && actor.InvestorId == post.InvestorId);

    private static StartupPost NewPost(Actor actor, PostCategory category) =>
        new() { StartupId = actor.IsFounder ? actor.StartupId : null, InvestorId = actor.IsInvestor ? actor.InvestorId : null, Category = category };

    public async Task<bool> IsPublishedByOwnerAsync(Actor actor, int id, CancellationToken ct = default) =>
        await posts.SnapshotAsync(id, ct) is { IsLive: true } post && Owns(actor, post) && await IsPublisherAsync(actor, false, ct);

    public async Task<Result> RemoveAsync(Actor actor, int id, CancellationToken ct = default)
    {
        await using var tx = await uow.BeginTransactionAsync(ct);
        if (!await CanInteractAsync(actor, ct)) return Result.Failure(Guard.Forbidden());
        var post = await posts.ForUpdateAsync(id, ct);
        if (post is null || !Owns(actor, post)) return Result.Failure(Guard.Forbidden());
        if (post.IsHidden) return Result.Success("Already removed.");
        post.IsHidden = true;
        if (await promotions.GetOpenForPostAsync(id, ct) is { } campaign)
        {
            campaign.Status = PromotionStatus.Completed;
            campaign.RemainingSeconds = 0;
            campaign.LastTickUtc = clock.UtcNow;
            campaign.PauseReason = null;
        }
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success("Removed from your publications and public feeds.");
    }

    public async Task<Result<int>> SaveDraftAsync(Actor actor, SubmitPostRequest request, CancellationToken ct = default)
    {
        await using var tx = await uow.BeginTransactionAsync(ct);
        if (!await CanInteractAsync(actor, ct)) return Guard.Forbidden("A verified founder or investor can save drafts.");
        if (!request.Category.CanPublish(actor.IsInvestor) || request.Title.Length > BusinessRules.PostTitleMax || request.Body.Length > BusinessRules.PostBodyMax)
            return new Error(ErrorCodes.Validation, "Check the category and text lengths.");
        StartupPost post;
        if (request.PostId is int id)
        {
            var existing = await posts.ForUpdateAsync(id, ct);
            if (existing is null || existing.IsHidden || !Owns(actor, existing) || existing.LiveTitle is not null ||
                (existing.Category == PostCategory.Reel) != (request.Category == PostCategory.Reel)) return Guard.Forbidden();
            post = existing;
        }
        else
        {
            post = NewPost(actor, request.Category);
            await posts.AddAsync(post, ct);
        }
        post.Category = request.Category;
        post.PendingTitle = request.Title.Trim();
        post.PendingBody = request.Body.Trim();
        post.PendingState = ModerationState.None;
        post.PendingReasonCode = null;
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success(post.Id, "Draft saved.");
    }

    public async Task<Result<int>> SubmitAsync(Actor actor, SubmitPostRequest request, CancellationToken ct = default)
    {
        if (!actor.IsFounder && !actor.IsInvestor) return Guard.Forbidden();
        if (await Guard.ValidateAsync(validator, request, ct) is { } invalid) return invalid;
        if (!request.Category.CanPublish(actor.IsInvestor)) return new Error(ErrorCodes.Validation, "Choose a category for your profile.");
        if (!await CanInteractAsync(actor, ct)) return new Error(ErrorCodes.NotVerified, "Publishing requires a verified profile.");
        if (request.ImageStorageKey is not null)
            return new Error(ErrorCodes.InvalidMedia, "Add images through the attachment upload.");
        var original = request.PostId is int id ? await posts.SnapshotAsync(id, ct) : null;
        if (request.PostId.HasValue && (original is null || original.IsHidden || !Owns(actor, original) ||
            (original.Category == PostCategory.Reel) != (request.Category == PostCategory.Reel))) return Guard.Forbidden();
        if (original is null ? request.Category == PostCategory.Reel : !await MediaReadyAsync(original, ct))
            return new Error(ErrorCodes.InvalidMedia, "A reel needs a video. All attachments must pass their file scans before publishing.");

        var title = request.Title.Trim();
        var body = request.Body.Trim();
        ContentSafetyResult? safety;
        try { safety = await model1.CheckAsync("post", $"{title}\n{body}", ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("AI Model 1 failed for post: {Error}", ex.GetType().Name);
            safety = null;
        }

        await using var tx = await uow.BeginTransactionAsync(ct);
        if (!await CanInteractAsync(actor, ct))
            return new Error(ErrorCodes.NotVerified, "Your publishing access changed. Refresh your profile before trying again.");
        StartupPost post;
        if (original is not null)
        {
            var current = await posts.ForUpdateAsync(original.Id, ct);
            if (current is null || !Unchanged(current, original))
                return new Error(ErrorCodes.Conflict, "This publication changed during review. Refresh to see the latest version.");
            if (!await MediaReadyAsync(current, ct))
                return new Error(ErrorCodes.InvalidMedia, "Check your attachment scans before publishing.");
            post = current;
        }
        else
        {
            post = NewPost(actor, request.Category);
            await posts.AddAsync(post, ct);
        }
        post.PendingTitle = title;
        post.PendingBody = body;
        post.PendingReasonCode = null;
        if (safety?.Outcome is not (SafetyOutcome.Reject or SafetyOutcome.Approve))
        {
            post.PendingState = ModerationState.AiUnavailable;
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new Error(ErrorCodes.AiTemporarilyUnavailable, "Safety check unavailable. Saved as a draft and not published." + (post.LiveTitle is null ? "" : " The last approved version stays live."));
        }
        if (safety.Outcome == SafetyOutcome.Reject)
        {
            post.PendingState = ModerationState.Rejected; post.PendingReasonCode = safety.ReasonCode is { Length: <= 60 } ? safety.ReasonCode : null;
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new Error(ErrorCodes.ContentRejected, SafetyFeedback.For(safety.ReasonCode) + (post.LiveTitle is null ? "" : " The last approved version stays live."));
        }
        post.Category = request.Category;
        post.LiveTitle = post.PendingTitle; post.LiveBody = post.PendingBody; post.PendingTitle = null; post.PendingBody = null;
        post.PendingState = ModerationState.Approved; post.PendingReasonCode = null; post.PublishedAtUtc ??= clock.UtcNow;
        await uow.SaveChangesAsync(ct);
        var isPrivate = actor.IsFounder && (await startups.GetByIdAsync(actor.StartupId!.Value, ct))?.PublicationStatus != PublicationStatus.Published;
        await tx.CommitAsync(ct);
        return Result.Success(post.Id, isPrivate
            ? "Post approved and saved. It becomes visible when you publish your startup page in Startup profile."
            : "Approved by the safety check and published.");
    }

    private async Task<IReadOnlyList<FeedItemDto>> MapAsync(Actor actor, IReadOnlyList<StartupPost> list, HashSet<int> promoted, CancellationToken ct)
    {
        var ids = list.Select(p => p.Id).ToList();
        var likes = await posts.CountReactionsAsync(ids, ct);
        var comments = await posts.CountCommentsAsync(ids, ct);
        var mine = actor.AccountId is int aid ? await posts.ReactedPostIdsAsync(aid, ids, ct) : [];
        var owners = (await startups.GetManyAsync(list.Select(p => p.StartupId).OfType<int>().Distinct().ToList(), ct)).ToDictionary(s => s.Id);
        var backers = (await investors.GetManyAsync(list.Select(p => p.InvestorId).OfType<int>().Distinct().ToList(), ct)).ToDictionary(i => i.Id);
        var photos = await profiles.PhotoIdsForAccountsAsync(backers.Values.Select(i => i.AccountId).ToList(), ct);
        var savedIds = actor.AccountId is int said && (actor.IsFounder || actor.IsInvestor) ? await saved.SavedPostIdsAsync(said, ct) : [];
        var latest = new Dictionary<int, IReadOnlyList<CommentDto>>();
        foreach (var p in list.Where(p => comments.GetValueOrDefault(p.Id) > 0).Take(20))
            latest[p.Id] = (await CommentsAsync(actor, p.Id, null, true, ct));
        var result = new List<FeedItemDto>();
        foreach (var p in list)
        {
            var startup = p.StartupId is int sid ? owners.GetValueOrDefault(sid) : null;
            var investor = p.InvestorId is int iid ? backers.GetValueOrDefault(iid) : null;
            if (startup is not { IsDeleted: false, IsSuspended: false } && investor is not { IsDeleted: false, IsSuspended: false }) continue;
            var photo = investor is not null && photos.TryGetValue(investor.AccountId, out var portrait) ? portrait : startup?.LogoMediaId;
            result.Add(new FeedItemDto(p.Id, p.StartupId, startup?.Name ?? investor!.DisplayName, startup?.Industry ?? investor!.PublicAffiliation,
                startup?.Location ?? investor!.Location, startup?.IsActiveVerifiedAt(clock.UtcNow) ?? investor!.IsActiveVerifiedAt(clock.UtcNow),
                startup?.ColorIndex ?? investor!.ColorIndex, p.Category,
                p.LiveTitle!, p.LiveBody!, p.ImageStorageKey, p.PublishedAtUtc ?? p.CreatedAtUtc, likes.GetValueOrDefault(p.Id), comments.GetValueOrDefault(p.Id),
                p.ShareCount, mine.Contains(p.Id), promoted.Contains(p.Id), startup?.Tagline ?? "", startup?.Stage, photo is int mid ? UrlRewrite.Media(mid) : null,
                p.VideoMediaId is null ? null : UrlRewrite.Media(p.VideoMediaId), p.PosterMediaId is null ? null : UrlRewrite.Media(p.PosterMediaId), p.VideoSeconds,
                p.ViewCount, savedIds.Contains(p.Id), latest.GetValueOrDefault(p.Id) ?? [], p.InvestorId,
                startup is { PublicationStatus: PublicationStatus.Published, CoverMediaId: int cover } ? UrlRewrite.Media(cover) : null));
        }
        return result;
    }

    public async Task<IReadOnlyList<FeedItemDto>> SavedPageAsync(Actor actor, PostCategory? category, int page, int take, CancellationToken ct)
    {
        if (actor.AccountId is not int id || !(actor.IsFounder || actor.IsInvestor)) return [];
        var rows = await posts.ListSavedAsync(id, category, (Math.Clamp(page, 1, int.MaxValue / 50) - 1) * 50, Math.Clamp(take, 1, 51), ct);
        return await MapAsync(actor, rows, [], ct);
    }

    /// <summary>"For you": promoted first (always labelled), then engagement with recency decay, plus investor relevance.</summary>
    public async Task<IReadOnlyList<FeedItemDto>> GetFeedAsync(Actor actor, string tab, PostCategory? category, int take, CancellationToken ct = default)
    {
        take = Math.Clamp(take, 1, 50);
        if (tab == "saved") return await SavedPageAsync(actor, category, 1, take, ct);
        var live = await posts.ListLiveAsync(category, 200, tab != "latest", ct);
        var activePromos = await promotions.ActiveIdsByPostAsync(live.Select(p => p.Id).ToList(), ct);
        var items = await MapAsync(actor, live, activePromos.Keys.ToHashSet(), ct);
        var usedFallback = false;
        IEnumerable<FeedItemDto> ordered;
        if (tab == "latest") ordered = items.OrderByDescending(i => i.PublishedAtUtc);
        else
        {
            var now = clock.UtcNow;
            Dictionary<int, int> relevance = [];
            if (actor.IsInvestor && await investors.GetByIdAsync(actor.InvestorId!.Value, ct) is { } me)
            {
                var includeGoal = me.IsActiveVerifiedAt(clock.UtcNow);
                var owners = await startups.GetManyAsync(items.Select(i => i.StartupId).OfType<int>().Distinct().ToList(), ct);
                var pool = owners.Select(s => MatchingFacade.ToProfile(s, includeGoal)).ToList();
                var ranked = await ranker.RankAsync(MatchingFacade.ToProfile(me, true), pool, ct);
                usedFallback = ranked.Fallback;
                relevance = ranked.Scores.ToDictionary(s => s.CandidateId, s => s.Score);
            }
            ordered = items.OrderByDescending(i => i.IsPromoted)
                .ThenByDescending(i => (i.Likes * 3 + i.Comments * 4 + i.Shares * 2) / (1 + (now - i.PublishedAtUtc).TotalDays * 0.35) + (i.StartupId is int sid ? relevance.GetValueOrDefault(sid) : 0) * 0.8);
        }
        var page = ordered.Take(take).ToList();
        var shown = page.Where(p => p.IsPromoted).Select(p => activePromos[p.Id]).ToList();
        if (shown.Count > 0) await promotions.RecordImpressionsAsync(shown, usedFallback, ct);
        return page;
    }

    public async Task<Result<PostDetailDto>> GetDetailAsync(Actor actor, int postId, int? before = null, CancellationToken ct = default)
    {
        var p = await posts.GetLiveAsync(postId, ct);
        if (p is null) return Guard.NotFound("Post");
        var promo = await promotions.GetRunningForPostAsync(p.Id, ct);
        var item = (await MapAsync(actor, [p], promo?.IsRunningAt(clock.UtcNow) == true ? [p.Id] : [], ct)).SingleOrDefault();
        if (item is null) return Guard.NotFound("Post");
        p.ViewCount++;
        await uow.SaveChangesAsync(ct);
        return Result.Success(new PostDetailDto(item with { Views = p.ViewCount }, await CommentsAsync(actor, p.Id, before, false, ct), p.ViewCount, await CanInteractAsync(actor, ct)));
    }

    private async Task<IReadOnlyList<CommentDto>> CommentsAsync(Actor actor, int postId, int? before, bool preview, CancellationToken ct)
    {
        var list = await posts.ListCommentsAsync(postId, before, preview, ct);
        var photos = await profiles.PhotoIdsForAccountsAsync(list.Where(c => c.DeletedAtUtc == null).Select(c => c.AuthorAccountId).Distinct().ToList(), ct);
        return list.Select(c => c.DeletedAtUtc.HasValue
            ? new CommentDto(c.Id, c.ParentCommentId, c.Depth, "", "", c.CreatedAtUtc, false, Deleted: true)
            : new CommentDto(c.Id, c.ParentCommentId, c.Depth, c.AuthorName, c.Body, c.CreatedAtUtc, c.AuthorAccountId == actor.AccountId,
            photos.TryGetValue(c.AuthorAccountId, out var ph) ? UrlRewrite.Media(ph) : null)).ToList();
    }

    public async Task<IReadOnlyList<FeedItemDto>> ListForStartupAsync(Actor actor, int startupId, CancellationToken ct = default) =>
        await MapAsync(actor, await posts.ListByStartupAsync(startupId, true, ct), [], ct);

    public async Task<IReadOnlyList<FeedItemDto>> ListForInvestorAsync(Actor actor, int investorId, CancellationToken ct = default) =>
        await MapAsync(actor, await posts.ListByInvestorAsync(investorId, true, ct), [], ct);

    public async Task<IReadOnlyList<OwnPostDto>> ListOwnAsync(Actor actor, CancellationToken ct = default)
    {
        if (!await IsPublisherAsync(actor, false, ct)) return [];
        var owned = actor.IsFounder && actor.StartupId is int sid ? await posts.ListByStartupAsync(sid, false, ct)
            : actor.IsInvestor ? await posts.ListByInvestorAsync(actor.InvestorId!.Value, false, ct) : [];
        var result = new List<OwnPostDto>();
        var open = actor.IsFounder && actor.StartupId is int ownerId
            ? (await promotions.ListForStartupAsync(ownerId, ct)).Where(c => c.Status == PromotionStatus.Paused || c.IsRunningAt(clock.UtcNow))
                .Select(c => c.PostId).ToHashSet() : [];
        foreach (var p in owned.Where(p => !p.IsHidden))
            result.Add(new OwnPostDto(p.Id, p.Category, p.LiveTitle, p.PendingTitle, p.PendingState, p.PendingReasonCode, p.IsHidden, open.Contains(p.Id), p.PendingBody ?? p.LiveBody,
                p.VideoMediaId is int video ? UrlRewrite.Media(video) : null, p.PosterMediaId is int poster ? UrlRewrite.Media(poster) : null, p.PublishedAtUtc));
        return result;
    }

    public async Task<Result<bool>> ToggleLikeAsync(Actor actor, int postId, CancellationToken ct = default)
    {
        if (!await CanInteractAsync(actor, ct)) return Guard.Forbidden("Only signed-in verified founders and investors can like posts.");
        var p = await posts.GetLiveAsync(postId, ct);
        if (p is null) return Guard.NotFound("Post");
        var existing = await posts.GetReactionAsync(postId, actor.AccountId!.Value, ct);
        if (existing is null)
        {
            await posts.AddReactionAsync(new PostReaction { PostId = postId, ActorAccountId = actor.AccountId.Value }, ct);
            if (await promotions.GetRunningForPostAsync(postId, ct) is { } promo) promo.Engagements++;
        }
        else posts.RemoveReaction(existing);
        try { await uow.SaveChangesAsync(ct); }
        catch (PersistenceConflictException) { return Result.Success(true); }   // unique (post, account): double-click is harmless
        return Result.Success(existing is null);
    }

    public async Task<Result<int>> CommentAsync(Actor actor, int postId, int? parentCommentId, string body, CancellationToken ct = default)
    {
        if (!await CanInteractAsync(actor, ct)) return Guard.Forbidden("Only signed-in verified founders and investors can comment.");
        if (string.IsNullOrWhiteSpace(body) || body.Length > BusinessRules.CommentMax) return new Error(ErrorCodes.Validation, "Comments must be 1–1,000 characters.");
        var p = await posts.GetLiveAsync(postId, ct);
        if (p is null) return Guard.NotFound("Post");
        var depth = 1;
        if (parentCommentId is int pid)
        {
            var parent = await posts.GetCommentAsync(pid, ct);
            if (parent is null || parent.DeletedAtUtc != null || parent.PostId != postId) return Guard.NotFound("Comment");
            if (parent.Depth >= BusinessRules.MaxCommentDepth) return new Error(ErrorCodes.Validation, "Replies are limited to three levels.");
            depth = parent.Depth + 1;
        }
        // Deliberately NO call to the content-safety model here (FR-107, acceptance test 25).
        var comment = new PostComment { PostId = postId, ParentCommentId = parentCommentId, Depth = depth, AuthorAccountId = actor.AccountId!.Value, AuthorName = await names.CurrentNameAsync(actor, ct), Body = body.Trim() };
        await posts.AddCommentAsync(comment, ct);
        if (await promotions.GetRunningForPostAsync(postId, ct) is { } promo) promo.Engagements++;
        await uow.SaveChangesAsync(ct);
        return Result.Success(comment.Id);
    }

    public async Task<Result> DeleteCommentAsync(Actor actor, int commentId, CancellationToken ct = default)
    {
        var c = await posts.GetCommentAsync(commentId, ct);
        if (c is null) return Result.Failure(Guard.NotFound("Comment"));
        if (c.AuthorAccountId != actor.AccountId && !actor.IsAdmin(AdminRole.Moderator)) return Result.Failure(Guard.Forbidden("You can only remove your own comments."));
        c.DeletedAtUtc = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
        return Result.Success("Comment removed.");
    }

    public async Task<Result<string>> ShareAsync(Actor actor, int postId, CancellationToken ct = default)
    {
        if (!await CanInteractAsync(actor, ct)) return Guard.Forbidden("Only verified founders and investors can share posts.");
        var p = await posts.GetLiveAsync(postId, ct);
        if (p is null) return Guard.NotFound("Post");
        p.ShareCount++;
        if (await promotions.GetRunningForPostAsync(postId, ct) is { } promo) promo.Clicks++;
        await uow.SaveChangesAsync(ct);
        return Result.Success<string>($"/posts/{p.Id}");
    }

    public async Task<Result<bool>> ToggleSaveAsync(Actor actor, int postId, CancellationToken ct = default)
    {
        if (!(actor.IsFounder || actor.IsInvestor)) return Guard.Forbidden("Sign in as a founder or investor to save posts.");
        var p = await posts.GetLiveAsync(postId, ct);
        if (p is null) return Guard.NotFound("Post");
        var existing = await saved.GetAsync(postId, actor.AccountId!.Value, ct);
        if (existing is null) await saved.AddAsync(new SavedPost { PostId = postId, AccountId = actor.AccountId.Value }, ct); else saved.Remove(existing);
        try { await uow.SaveChangesAsync(ct); } catch (PersistenceConflictException) { return Result.Success(true); }
        return Result.Success(existing is null, existing is null ? "Saved. Find it under Saved in your feed." : "Removed from saved.");
    }

    public Task<Result> AttachImageAsync(Actor actor, int postId, UploadedFile file, CancellationToken ct = default) =>
        AttachAsync(actor, postId, MediaKind.PostImage, file, null, ct);

    public Task<Result> AttachVideoAsync(Actor actor, int postId, UploadedFile video, UploadedFile? poster, CancellationToken ct = default) =>
        AttachAsync(actor, postId, MediaKind.PostVideo, video, poster, ct);

    private async Task<Result> AttachAsync(Actor actor, int postId, MediaKind kind, UploadedFile file, UploadedFile? poster, CancellationToken ct)
    {
        if (!await CanInteractAsync(actor, ct)) return Result.Failure(ErrorCodes.NotVerified, "Publishing media requires a verified profile.");
        var post = await posts.SnapshotAsync(postId, ct);
        if (post is null || post.IsHidden || !Owns(actor, post)) return Result.Failure(Guard.Forbidden());
        var image = kind == MediaKind.PostImage;
        if ((image && (post.LiveTitle is not null || post.Category == PostCategory.Reel)) ||
            (post.Category == PostCategory.Reel && post.LiveTitle is not null))
            return Result.Failure(ErrorCodes.Validation, "Create a new draft to share this media.");

        var accepted = await intake.PreparePostMediaAsync(kind, file, post.StartupId, actor.AccountId, null, ct);
        if (accepted.IsFailure) return accepted;
        var cover = poster is null ? null : await intake.PreparePostMediaAsync(MediaKind.VideoPoster, poster, post.StartupId, actor.AccountId, null, ct);
        if (cover is { IsFailure: true }) return cover;

        var oldVideo = post.VideoMediaId;
        var oldPoster = post.PosterMediaId;
        await using (var tx = await uow.BeginTransactionAsync(ct))
        {
            if (!await CanInteractAsync(actor, ct)) return Result.Failure(Guard.Forbidden());
            var current = await posts.ForUpdateAsync(postId, ct);
            if (current is null || !Unchanged(current, post))
                return Result.Failure(ErrorCodes.Conflict, "This post changed during upload. Refresh and try again.");
            if (current.IsLive && (accepted.Value!.ScanStatus != ScanStatus.Clean || cover?.Value is { ScanStatus: not ScanStatus.Clean }))
                return Result.Failure(ErrorCodes.InvalidMedia, "The replacement must pass scanning. The original is unchanged.");
            post = current;
            await media.AddAsync(accepted.Value!, ct);
            if (cover?.Value is { } posterAsset) await media.AddAsync(posterAsset, ct);
            await uow.SaveChangesAsync(ct);
            post.VideoMediaId = image ? null : accepted.Value!.Id;
            post.VideoSeconds = image ? null : file.DurationSeconds;
            post.PosterMediaId = image ? accepted.Value!.Id : cover?.Value?.Id;
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        // Old files are retired only after the replacement is durable.
        await intake.DiscardAsync(oldVideo, clock.UtcNow, ct);
        await intake.DiscardAsync(oldPoster, clock.UtcNow, ct);
        if (oldVideo.HasValue || oldPoster.HasValue) await uow.SaveChangesAsync(ct);
        return Result.Success(image ? "Image added." : "Video added.");
    }
}

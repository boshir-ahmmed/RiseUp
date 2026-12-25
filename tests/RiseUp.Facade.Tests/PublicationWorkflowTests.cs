using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Facade.Common;
using RiseUp.Facade.Posts;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public class PublicationWorkflowTests
{
    private sealed class Review : IContentSafetyModel
    {
        public Func<Task> During { get; set; } = () => Task.CompletedTask;
        public SafetyOutcome Decision { get; set; } = SafetyOutcome.Approve;
        public async Task<ContentSafetyResult> CheckAsync(string purpose, string text, CancellationToken ct = default)
        {
            await During();
            return new(Decision, null, "fixture");
        }
    }

    private static SubmitPostRequest Update => new(null, PostCategory.Products, "New dispatch tool", "Our team launched a dispatch tool today.");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EligibilityMustStillHoldWhenReviewReturns(bool startup)
    {
        var review = new Review();
        await using var h = await TestHost.CreateAsync(configure: s => s.AddSingleton<IContentSafetyModel>(review));
        var author = startup ? await h.Founder() : await h.Investor();
        var request = startup ? Update : Update with { Category = PostCategory.FounderAdvice };
        var draft = await h.Run<IPostFacade, Result<int>>(p => p.SaveDraftAsync(author, request));
        Assert.True(draft.IsSuccess);
        review.During = async () => await h.Db(async db =>
        {
            if (startup) (await db.Startups.SingleAsync(s => s.Id == author.StartupId)).VerifiedUntilUtc = h.Clock.UtcNow;
            else (await db.InvestorProfiles.SingleAsync(i => i.Id == author.InvestorId)).IsSuspended = true;
            return await db.SaveChangesAsync();
        });
        var result = await h.Run<IPostFacade, Result<int>>(p => p.SubmitAsync(author, request with { PostId = draft.Value }));
        Assert.True(result.IsFailure);
        var row = await h.Db(db => db.Posts.SingleAsync(p => p.Id == draft.Value));
        Assert.Null(row.LiveTitle);
        Assert.Equal(request.Title, row.PendingTitle);
    }

    [Fact]
    public async Task DelayedReviewCannotPublishOverNewerDraft()
    {
        var review = new Review();
        await using var h = await TestHost.CreateAsync(configure: s => s.AddSingleton<IContentSafetyModel>(review));
        var author = await h.Founder();
        var id = (await h.Run<IPostFacade, Result<int>>(p => p.SaveDraftAsync(author, Update))).Value;
        var request = Update with { PostId = id };
        review.During = async () =>
        {
            var saved = await h.Run<IPostFacade, Result<int>>(p => p.SaveDraftAsync(author, request with { Title = "Later revision" }));
            Assert.True(saved.IsSuccess);
        };
        var result = await h.Run<IPostFacade, Result<int>>(p => p.SubmitAsync(author, request));
        Assert.Equal(ErrorCodes.Conflict, result.Error.Code);
        var row = await h.Db(db => db.Posts.SingleAsync(p => p.Id == id));
        Assert.Null(row.LiveTitle);
        Assert.Equal("Later revision", row.PendingTitle);
    }

    [Fact]
    public async Task UnknownReviewVerdictKeepsPreviousApprovalAndSavesRevision()
    {
        var review = new Review();
        await using var h = await TestHost.CreateAsync(configure: s => s.AddSingleton<IContentSafetyModel>(review));
        var author = await h.Founder();
        var first = await h.Run<IPostFacade, Result<int>>(p => p.SubmitAsync(author, Update));
        Assert.True(first.IsSuccess);
        review.Decision = (SafetyOutcome)42;
        var result = await h.Run<IPostFacade, Result<int>>(p => p.SubmitAsync(author, Update with { PostId = first.Value, Title = "Changed" }));
        Assert.Equal(ErrorCodes.AiTemporarilyUnavailable, result.Error.Code);
        var row = await h.Db(db => db.Posts.SingleAsync(p => p.Id == first.Value));
        Assert.Equal(Update.Title, row.LiveTitle);
        Assert.Equal("Changed", row.PendingTitle);
    }

    [Fact]
    public async Task PublicationAndDraftsRequireTheCurrentAccount()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var investor = await h.Investor();
        var draft = await h.Run<IPostFacade, Result<int>>(p => p.SaveDraftAsync(owner, Update));
        Assert.True(draft.IsSuccess);
        foreach (var stale in new[] { owner with { AccountId = (await h.PendingFounder()).AccountId },
            investor with { AccountId = (await h.Imran()).AccountId }, await h.Team(), Actor.Anonymous })
        {
            var request = stale.IsInvestor ? Update with { Category = PostCategory.OfficeHours } : Update;
            Assert.Empty(await h.Run<IPostFacade, IReadOnlyList<OwnPostDto>>(p => p.ListOwnAsync(stale)));
            Assert.True((await h.Run<IPostFacade, Result<int>>(p => p.SaveDraftAsync(stale, request))).IsFailure);
            Assert.True((await h.Run<IPostFacade, Result<int>>(p => p.SubmitAsync(stale, request))).IsFailure);
        }
        Assert.Equal(0, h.Model1.Calls);
    }

    [Fact]
    public async Task ImageLimitAndBothVideoScansAreEnforced()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var draft = await h.Run<IPostFacade, Result<int>>(p => p.SaveDraftAsync(owner, Update));
        var image = await h.UploadAsync([1, 2], "photo.jpg", "image/jpeg");
        var tooLarge = image with { SizeBytes = BusinessRules.PostImageMaxBytes + 1 };
        Assert.True((await h.Run<IPostFacade, Result>(p => p.AttachImageAsync(owner, draft.Value, tooLarge))).IsFailure);
        var reel = Update with { Category = PostCategory.Reel };
        var id = (await h.Run<IPostFacade, Result<int>>(p => p.SaveDraftAsync(owner, reel))).Value;
        var video = await h.UploadAsync([1, 2, 3], "tour.mp4", "video/mp4", 10);
        var poster = await h.UploadAsync([1, 2], "poster.jpg", "image/jpeg");
        Assert.True((await h.Run<IPostFacade, Result>(p => p.AttachVideoAsync(owner, id, video, poster))).IsSuccess);
        await h.Db(async db =>
        {
            (await db.MediaAssets.SingleAsync(a => a.StorageKey == poster.StorageKey)).ScanStatus = ScanStatus.Pending;
            return await db.SaveChangesAsync();
        });
        var publish = await h.Run<IPostFacade, Result<int>>(p => p.SubmitAsync(owner, reel with { PostId = id }));
        Assert.Equal(ErrorCodes.InvalidMedia, publish.Error.Code);
        Assert.Null(await h.Db(db => db.Posts.Where(p => p.Id == id).Select(p => p.LiveTitle).SingleAsync()));
    }

    private sealed class ReviewScanner : IMalwareScanner
    {
        public Func<Task> During { get; set; } = () => Task.CompletedTask;
        public async Task<ScanVerdict> ScanAsync(Stream content, CancellationToken ct = default)
        {
            await During();
            return ScanVerdict.Clean;
        }
    }

    [Fact]
    public async Task SuspensionDuringVideoReplacementLeavesOriginalAttachmentIntact()
    {
        var scanner = new ReviewScanner();
        await using var h = await TestHost.CreateAsync(configure: s => s.AddSingleton<IMalwareScanner>(scanner));
        var owner = await h.Founder();
        var draft = await h.Run<IPostFacade, Result<int>>(p => p.SaveDraftAsync(owner, Update));
        var image = await h.UploadAsync([1, 2, 3], "at-limit.jpg", "image/jpeg");
        var original = image with { SizeBytes = BusinessRules.PostImageMaxBytes };
        Assert.True((await h.Run<IPostFacade, Result>(p => p.AttachImageAsync(owner, draft.Value, original))).IsSuccess);
        Assert.True((await h.Run<IPostFacade, Result<int>>(p => p.SubmitAsync(owner, Update with { PostId = draft.Value }))).IsSuccess);
        var video = await h.UploadAsync([1, 2, 3], "replacement.mp4", "video/mp4", 15);
        scanner.During = async () => await h.Db(async db =>
        {
            (await db.Startups.SingleAsync(s => s.Id == owner.StartupId)).IsSuspended = true;
            return await db.SaveChangesAsync();
        });
        var result = await h.Run<IPostFacade, Result>(p => p.AttachVideoAsync(owner, draft.Value, video, null));
        Assert.True(result.IsFailure);
        var post = await h.Db(db => db.Posts.SingleAsync(p => p.Id == draft.Value));
        Assert.Null(post.VideoMediaId);
        Assert.True(await h.Db(db => db.MediaAssets.AnyAsync(m => m.Id == post.PosterMediaId &&
            m.StorageKey == image.StorageKey && m.DeletedAtUtc == null)));
        Assert.False(await h.Db(db => db.MediaAssets.AnyAsync(m => m.StorageKey == video.StorageKey)));
    }

    [Fact]
    public async Task PrivateStartupPostsStayOutOfPublicProfileAndOwnerKeepsStudioAccess()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var startup = owner.StartupId!.Value;
        var post = await h.Run<IPostFacade, Result<int>>(p => p.SubmitAsync(owner, Update));
        Task<IReadOnlyList<FeedItemDto>> PublicPosts() =>
            h.Run<IPostFacade, IReadOnlyList<FeedItemDto>>(p => p.ListForStartupAsync(Actor.Anonymous, startup));
        Assert.Contains(await PublicPosts(), item => item.Id == post.Value);
        await h.Db(async db =>
        {
            (await db.Startups.SingleAsync(s => s.Id == startup)).PublicationStatus = PublicationStatus.Draft;
            return await db.SaveChangesAsync();
        });
        Assert.Empty(await PublicPosts());
        Assert.Contains(await h.Run<IPostFacade, IReadOnlyList<OwnPostDto>>(p => p.ListOwnAsync(owner)), item => item.Id == post.Value);
    }
}

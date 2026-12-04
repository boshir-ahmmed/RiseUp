using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Facade.Common;
using RiseUp.Facade.Media;
using RiseUp.Facade.Posts;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public class InvestorPublishingTests
{
    [Fact]
    public async Task InvestorOwnsModeratedPostsAndReelsAcrossFeedProfileAndMedia()
    {
        await using var host = await TestHost.CreateAsync();
        var investor = await host.Investor();
        var founder = await host.Founder();
        var other = await host.SignIn("imran@angel.example");
        var request = new SubmitPostRequest(null, PostCategory.InvestmentThesis, "Early logistics", "We look for repeat orders from paying customers.");
        Task<Result<int>> Publish(Actor actor, SubmitPostRequest input) =>
            host.Run<IPostFacade, Result<int>>(p => p.SubmitAsync(actor, input));
        Task<IReadOnlyList<FeedItemDto>> Profile() =>
            host.Run<IPostFacade, IReadOnlyList<FeedItemDto>>(p => p.ListForInvestorAsync(Actor.Anonymous, investor.InvestorId!.Value));
        var published = await Publish(investor, request);
        Assert.True(published.IsSuccess, published.Error.Message);
        Assert.True((await Publish(founder, request)).IsFailure);
        Assert.True((await Publish(other, request with { PostId = published.Value })).IsFailure);
        Assert.True((await Publish(investor, request with { PostId = published.Value, Body = "Guaranteed returns" })).IsFailure);
        Assert.Equal(request.Body, Assert.Single(await Profile()).Body);

        var reel = request with { Category = PostCategory.Reel, Title = "What to bring to office hours" };
        var draft = await host.Run<IPostFacade, Result<int>>(p => p.SaveDraftAsync(investor, reel));
        var submission = reel with { PostId = draft.Value };
        Assert.True((await Publish(investor, submission)).IsFailure);
        var video = await host.UploadAsync([1, 2, 3], "office-hours.mp4", "video/mp4", 12);
        Assert.True((await host.Run<IPostFacade, Result>(p => p.AttachVideoAsync(other, draft.Value, video, null))).IsFailure);
        Assert.True((await host.Run<IPostFacade, Result>(p => p.AttachVideoAsync(investor, draft.Value, video, null))).IsSuccess);
        var id = await host.Db(db => db.MediaAssets.Where(m => m.StorageKey == video.StorageKey).Select(m => m.Id).SingleAsync());
        Task<Result<MediaStream>> Media() => host.Run<IMediaFacade, Result<MediaStream>>(m => m.OpenAsync(Actor.Anonymous, id, false));
        Assert.True((await Media()).IsFailure);
        Assert.True((await Publish(investor, submission)).IsSuccess);
        await using (var stream = (await Media()).Value!.Content) { Assert.True(stream.CanRead); }
        Assert.Equal(2, (await Profile()).Count);
        var feed = await host.Run<IPostFacade, IReadOnlyList<FeedItemDto>>(p => p.GetFeedAsync(Actor.Anonymous, "latest", PostCategory.Reel, 50));
        Assert.Equal($"/investors/{investor.InvestorId}", Assert.Single(feed, p => p.Id == draft.Value).AuthorUrl);
        await host.Db(async db =>
        {
            (await db.InvestorProfiles.SingleAsync(i => i.Id == investor.InvestorId)).IsSuspended = true;
            return await db.SaveChangesAsync();
        });
        Assert.Empty(await Profile());
        Assert.True((await Media()).IsFailure);
        Assert.True((await Publish(investor, request)).IsFailure);
    }
}

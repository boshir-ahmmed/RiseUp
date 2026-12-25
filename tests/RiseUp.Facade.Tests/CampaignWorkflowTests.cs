using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Facade.Common;
using RiseUp.Facade.Posts;
using RiseUp.Facade.Promotions;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public class CampaignWorkflowTests
{
    private static async Task<int> Publish(TestHost h, Actor owner)
    {
        var published = await h.Run<IPostFacade, Result<int>>(p => p.SubmitAsync(owner,
            new(null, PostCategory.Products, "Product update", "A new tracking dashboard for our customers.")));
        Assert.True(published.IsSuccess);
        return published.Value;
    }

    [Fact]
    public async Task StaleOwnerCannotSeeCampaignsOrSpendPurchasedCredits()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var stale = owner with { AccountId = (await h.PendingFounder()).AccountId };
        var id = await Publish(h, owner);
        var before = await h.Db(db => db.TokenLedger.CountAsync());
        Assert.True((await h.Run<IPromotionFacade, Result<int>>(f => f.PurchaseAsync(stale, id, 1))).IsFailure);
        Assert.Equal(before, await h.Db(db => db.TokenLedger.CountAsync()));
        Assert.Empty(await h.Run<IPromotionFacade, IReadOnlyList<PromotionDto>>(f => f.ListForStartupAsync(stale)));
    }

    [Fact]
    public async Task DelayedWorkerStopsServingAtVerificationExpiryAndBanksOnlyEligibleTime()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var id = await Publish(h, owner);
        await h.Db(async db =>
        {
            (await db.Startups.SingleAsync(s => s.Id == owner.StartupId)).VerifiedUntilUtc = h.Clock.UtcNow.AddHours(4);
            return await db.SaveChangesAsync();
        });
        var campaign = await h.Run<IPromotionFacade, Result<int>>(f => f.PurchaseAsync(owner, id, 1));
        Assert.True(campaign.IsSuccess);
        h.Clock.Advance(TimeSpan.FromHours(4));
        var feed = await h.Run<IPostFacade, IReadOnlyList<FeedItemDto>>(p => p.GetFeedAsync(Actor.Anonymous, "for-you", null, 50));
        Assert.DoesNotContain(feed, item => item.Id == id && item.IsPromoted);
        h.Clock.Advance(TimeSpan.FromDays(2));
        await h.Run<IPromotionFacade, int>(f => f.RunClockAsync());
        var row = await h.Db(db => db.Promotions.SingleAsync(p => p.Id == campaign.Value));
        Assert.Equal(PromotionStatus.Paused, row.Status);
        Assert.Equal(20 * 3600, row.RemainingSeconds);
        Assert.Equal(0, row.Impressions);
    }

    [Fact]
    public async Task OwnerCanRenewAtExactEndWithoutWaitingForWorker()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var id = await Publish(h, owner);
        Task<Result<int>> Buy() => h.Run<IPromotionFacade, Result<int>>(f => f.PurchaseAsync(owner, id, 1));
        var first = await Buy();
        Assert.True(first.IsSuccess);
        h.Clock.Advance(TimeSpan.FromDays(1));
        var list = await h.Run<IPromotionFacade, IReadOnlyList<PromotionDto>>(f => f.ListForStartupAsync(owner));
        Assert.Equal(PromotionStatus.Completed, list.Single(p => p.Id == first.Value).Status);
        Assert.True((await Buy()).IsSuccess);
        Assert.True((await Buy()).IsFailure);
        Assert.Equal(2, await h.Db(db => db.TokenLedger.CountAsync(l => l.Reference == $"post:{id}")));
    }

    [Fact]
    public async Task WithdrawalEndsPaidPlacementWithoutRefundAndCannotBeReopened()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var investor = await h.Investor();
        var id = await Publish(h, owner);
        var campaign = await h.Run<IPromotionFacade, Result<int>>(f => f.PurchaseAsync(owner, id, 1));
        Assert.True(campaign.IsSuccess);
        var before = await h.Db(db => db.TokenLedger.CountAsync());
        Task<Result> Remove(Actor who) => h.Run<IPostFacade, Result>(p => p.RemoveAsync(who, id));
        Assert.True((await Remove(investor)).IsFailure);
        Assert.True((await Remove(owner)).IsSuccess);
        Assert.True((await Remove(owner)).IsSuccess);
        var row = await h.Db(db => db.Promotions.SingleAsync(p => p.Id == campaign.Value));
        Assert.Equal(PromotionStatus.Completed, row.Status);
        Assert.Equal(0, row.RemainingSeconds);
        var edit = await h.Run<IPostFacade, Result<int>>(p => p.SubmitAsync(owner,
            new(id, PostCategory.Products, "Edited", "Updated launch date for the dashboard.")));
        Assert.True(edit.IsFailure);
        Assert.True((await h.Run<IPromotionFacade, Result<int>>(p => p.PurchaseAsync(owner, id, 1))).IsFailure);
        Assert.Equal(before, await h.Db(db => db.TokenLedger.CountAsync()));
        Assert.DoesNotContain(await h.Run<IPostFacade, IReadOnlyList<FeedItemDto>>(p =>
            p.ListForStartupAsync(Actor.Anonymous, owner.StartupId!.Value)), p => p.Id == id);
    }
}

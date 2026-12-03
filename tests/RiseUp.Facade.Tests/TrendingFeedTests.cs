using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Entities.Startups;
using RiseUp.Facade.Startups;

namespace RiseUp.Facade.Tests;

public class TrendingFeedTests
{
    [Fact]
    public async Task RanksCurrentVerifiedStartupsByRecentViewsThenLifetimeViews()
    {
        await using var host = await TestHost.CreateAsync();
        var now = host.Clock.UtcNow;
        var (popular, rising, hidden) = await host.Db(async db =>
        {
            await db.ProfileViewEvents.ExecuteDeleteAsync();
            var startups = await db.Startups.Where(s => s.VerificationStatus == VerificationStatus.Verified && s.VerifiedUntilUtc > now)
                .OrderBy(s => s.Id).Take(3).ToListAsync();
            startups[0].ViewCount = 10000;
            startups[1].ViewCount = 5;
            startups[2].IsSuspended = true;
            foreach (var (index, days) in new[] { (0, 8), (1, 1), (1, 7), (2, 0) })
                db.ProfileViewEvents.Add(new ProfileViewEvent { StartupId = startups[index].Id, ViewerKey = $"visitor-{index}-{days}", ViewedAtUtc = now.AddDays(-days) });
            await db.SaveChangesAsync();
            return (startups[0].Id, startups[1].Id, startups[2].Id);
        });

        var ranks = await host.Run<IStartupFacade, IReadOnlyList<TrendingStartupDto>>(f => f.TrendingAsync());
        Assert.Equal((rising, 2), (ranks[0].Id, ranks[0].RecentViews));
        Assert.Equal((popular, 0), (ranks[1].Id, ranks[1].RecentViews));
        Assert.DoesNotContain(ranks, s => s.Id == hidden);
    }
}

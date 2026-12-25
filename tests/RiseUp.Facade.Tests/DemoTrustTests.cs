using Microsoft.EntityFrameworkCore;
using RiseUp.DataAccess.Seed;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Verification;
using RiseUp.Facade.Investments;
using RiseUp.Facade.Verification;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public class DemoTrustTests
{
    [Fact]
    public async Task FullDemoShowsBothSidesSupportsPendingReviewAndPreservesEditsOnRepeat()
    {
        await using var h = await TestHost.CreateAsync(new() { ["Seed:IncludeNetwork"] = "true" });
        var owner = await h.Founder();
        var sid = owner.StartupId!.Value;
        Task<BusinessVerification?> Status() => h.Run<IProfileEvidenceFacade, BusinessVerification?>(f => f.BusinessStatusAsync(sid, default));
        var business = await Status();
        Assert.True(business!.Complete);
        Assert.Equal(BusinessDocumentType.Incorporation, business.RegistrationProof);
        Task<IReadOnlyList<PublishedInvestment>> Published() => h.Run<IInvestmentFacade, IReadOnlyList<PublishedInvestment>>(f => f.ForStartupAsync(sid, default));
        var listings = await Published();
        Assert.Contains(listings, i => i.AmountBdt is null);
        var documented = listings.First(i => i.DocumentReviewed && i.AmountBdt > 0);
        var portfolio = await h.Run<IInvestmentFacade, IReadOnlyList<PublishedInvestment>>(f => f.ForInvestorAsync(documented.InvestorId, default));
        Assert.Contains(documented, portfolio);

        var pending = await h.Db(db => (from c in db.Connections join r in db.InvestmentRevisions on c.Id equals r.ConnectionId
            where c.StartupId == sid && r.Decision == InvestmentDecision.Pending select new { c.InvestorId, r.Id }).SingleAsync());
        Assert.DoesNotContain(listings, r => r.InvestorId == pending.InvestorId);
        Task<Result> Approve() => h.Run<IInvestmentFacade, Result>(f => f.DecideAsync(owner, sid, pending.InvestorId, pending.Id, true, true, default));
        Assert.True((await Approve()).IsFailure);
        var opened = await h.Run<IInvestmentFacade, Result<Stream>>(f => f.OpenEvidenceAsync(owner, sid, pending.InvestorId, pending.Id, default));
        Assert.True(opened.IsSuccess);
        await opened.Value!.DisposeAsync();
        Assert.True((await Approve()).IsSuccess);
        Assert.DoesNotContain(await Published(), r => r.InvestorId == pending.InvestorId);

        async Task<int[]> Counts() => await h.Db(async db => new[]
        {
            await db.Set<ProfileEvidence>().CountAsync(),
            await db.Connections.CountAsync(),
            await db.InvestmentRevisions.CountAsync(),
            await db.Messages.CountAsync(),
            await db.Meetings.CountAsync(),
            await db.ConnectionRequests.CountAsync(),
            await db.InvestmentRevisions.CountAsync(r => r.InvestorApprovedPublication && r.CompanyApprovedPublication),
            await db.InvestmentRevisions.CountAsync(r => r.Decision == InvestmentDecision.Pending),
            await db.Startups.CountAsync(s => s.BusinessChecklistFingerprint != null)
        });
        var before = await Counts();
        // One of the original 84 proposals was accepted above, with both publication choices still private.
        Assert.Equal(new[] { 807, 682, 682, 2407, 681, 1350, 496, 83, 187 }, before);
        Assert.False(await h.Db(db => db.Connections.AnyAsync(c => !db.Messages.Any(m => m.ConversationId == c.ConversationId))));
        await h.Db(async db =>
        {
            (await db.Startups.FindAsync(sid))!.Tagline = "Edited after installation";
            var certificate = await db.Set<ProfileEvidence>().SingleAsync(e => e.StartupId == sid && e.DocumentType == BusinessDocumentType.Incorporation);
            certificate.ExpiresAtUtc = h.Clock.UtcNow;
            return await db.SaveChangesAsync();
        });
        await h.Run<DemoDataSeeder, bool>(async seed => { await seed.SeedAsync(); return true; });
        Assert.Equal(before, await Counts());
        Assert.Equal("Edited after installation", await h.Db(db => db.Startups.Where(s => s.Id == sid).Select(s => s.Tagline).SingleAsync()));
        Assert.Null((await Status())!.RegistrationProof);
        Assert.Equal(InvestmentDecision.Confirmed, await h.Db(db => db.InvestmentRevisions.Where(r => r.Id == pending.Id).Select(r => r.Decision).SingleAsync()));
    }
}

using Microsoft.EntityFrameworkCore;
using RiseUp.DataAccess.Seed;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Verification;
using RiseUp.Facade.ConnectionRequests;
using RiseUp.Facade.Investors;
using RiseUp.Facade.Investments;
using RiseUp.Facade.Verification;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public class DemoTrustTests
{
    [Fact]
    public async Task UpgradedDemoOpensVerifiedRecipientsAndPreservesSubsequentOptOuts()
    {
        await using var h = await TestHost.CreateAsync(new() { ["Seed:IncludeNetwork"] = "true" });
        var founder = await h.Founder();
        var imran = await h.Imran();
        var nusrat = await h.Nusrat();
        Task<IReadOnlyList<InvestorCardDto>> Cards() =>
            h.Run<IInvestorFacade, IReadOnlyList<InvestorCardDto>>(f => f.ListAsync(founder));
        Task Reseed() => h.Run<DemoDataSeeder, bool>(async seed => { await seed.SeedAsync(); return true; });

        // Simulate the defaults added by the trust migration on a previously populated demo.
        await h.Db(db => db.InvestorProfiles.ExecuteUpdateAsync(s => s
            .SetProperty(i => i.AffiliationVerified, false)
            .SetProperty(i => i.NoFeePledgeAcceptedAtUtc, (DateTime?)null)
            .SetProperty(i => i.ReceivePitches, i => i.Id != nusrat.InvestorId)));
        Assert.All(await Cards(), i => Assert.False(i.ReceivePitches));
        await Reseed();
        var recipients = await Cards();
        Assert.Equal(125, recipients.Count);
        Assert.All(recipients, i => Assert.True(i.ReceivePitches, i.Name));
        var pitch = await h.Run<IConnectionRequestFacade, Result<int>>(f => f.SendPitchAsync(founder,
            new(imran.InvestorId!.Value, "We are expanding freight routes and seeking a seed partner.", "demo-upgrade")));
        Assert.True(pitch.IsSuccess, pitch.Error.Message);

        Assert.True((await h.Run<IInvestorFacade, Result>(f => f.SetReceivePitchesAsync(nusrat, false))).IsSuccess);
        await Reseed();
        Assert.False((await Cards()).Single(i => i.Id == nusrat.InvestorId).ReceivePitches);
    }

    [Fact]
    public async Task DemoUpgradeSkipsEditedProfilesAndAffiliationReviews()
    {
        await using var h = await TestHost.CreateAsync();
        var imran = await h.Imran();
        var sadia = await h.Investor();
        var nusrat = await h.Nusrat();
        await h.Db(async db =>
        {
            await db.InvestorProfiles.Where(i => i.Id == imran.InvestorId || i.Id == sadia.InvestorId)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.AffiliationVerified, false)
                    .SetProperty(i => i.NoFeePledgeAcceptedAtUtc, (DateTime?)null));
            (await db.InvestorProfiles.FindAsync(imran.InvestorId))!.Bio = "Edited profile";
            db.Set<ProfileEvidence>().Add(new() { InvestorId = sadia.InvestorId, AccountId = sadia.AccountId, Label = "Review pending" });
            // This fixture already had trust fields when it was originally seeded with intake off.
            await db.InvestorProfiles.Where(i => i.Id == nusrat.InvestorId)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.ReceivePitches, false));
            return await db.SaveChangesAsync();
        });

        await h.Run<DemoDataSeeder, bool>(async seed => { await seed.SeedAsync(); return true; });
        var cards = await h.Run<IInvestorFacade, IReadOnlyList<InvestorCardDto>>(f => f.ListAsync(imran));
        Assert.False(cards.Single(i => i.Id == imran.InvestorId).ReceivePitches);
        Assert.False(cards.Single(i => i.Id == sadia.InvestorId).ReceivePitches);
        Assert.True(cards.Single(i => i.Id == nusrat.InvestorId).ReceivePitches);
    }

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

        var person = await h.Db(async db => { var i = await db.InvestorProfiles.AsNoTracking().SingleAsync(x => x.Id == documented.InvestorId);
            return new { i.Affiliation, i.InvestorType, Photo = (await db.MemberProfiles.SingleAsync(p => p.AccountId == i.AccountId)).PhotoMediaId }; });
        Assert.NotNull(person.Photo);
        Assert.Equal(person.Photo, documented.InvestorPhotoId);
        Assert.Equal(person.Affiliation, documented.InvestorAffiliation);
        var company = await h.Db(db => db.Startups.AsNoTracking().SingleAsync(s => s.Id == sid));
        Assert.NotEmpty(company.Industry);
        Assert.Equal(company.Industry, documented.StartupIndustry);
        Assert.Equal(company.LogoMediaId, documented.StartupLogoId);
        async Task Affiliation(bool verified) => await h.Db(async db =>
        {
            (await db.InvestorProfiles.SingleAsync(x => x.Id == documented.InvestorId)).AffiliationVerified = verified;
            return await db.SaveChangesAsync();
        });
        await Affiliation(false);
        Assert.Equal(person.InvestorType, (await Published()).First(i => i.InvestorId == documented.InvestorId).InvestorAffiliation);
        await Affiliation(true);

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

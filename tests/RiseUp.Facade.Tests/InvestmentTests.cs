using Microsoft.EntityFrameworkCore;
using RiseUp.Facade.Common;
using RiseUp.Facade.Investments;
using RiseUp.Facade.Media;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public class InvestmentTests
{
    [Fact]
    public async Task BothPartiesAgreeBeforePublicationAndCorrectionsNeedFreshReview()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder();
        var investor = await h.Investor();
        var outsider = await h.Imran();
        var team = await h.Team();
        int s = founder.StartupId!.Value, i = investor.InvestorId!.Value;
        var date = DateOnly.FromDateTime(h.Clock.UtcNow);
        Task<T> Run<T>(Func<IInvestmentFacade, Task<T>> action) => h.Run(action);
        Task<Result> Propose(Actor who, int previous, decimal sum, UploadedFile? file = null) =>
            Run(f => f.ProposeAsync(who, s, i, previous, sum, date, file, default));
        Task<Result> Decide(Actor who, int id, bool accept, bool reviewed = false) =>
            Run(f => f.DecideAsync(who, s, i, id, accept, reviewed, default));
        async Task<int> Latest() => (await Run(f => f.GetAsync(investor, s, i, default))).Value!.Latest!.Id;

        Assert.True((await Propose(outsider, 0, 100)).IsFailure);
        Assert.True((await Propose(team, 0, 100)).IsFailure);
        Assert.True((await Propose(founder, 0, 0)).IsFailure);
        var infected = await h.UploadAsync("%PDF EICAR-STANDARD-ANTIVIRUS-TEST-FILE"u8.ToArray(), "bad.pdf", "application/pdf");
        Assert.True((await Propose(founder, 0, 200, infected)).IsFailure);
        var proof = await h.UploadAsync("%PDF-1.4 demo evidence"u8.ToArray(), "proof.pdf", "application/pdf");
        Assert.True((await Propose(investor, 0, 140000.25m, proof)).IsSuccess);
        var first = await Latest();
        Assert.Empty(await Run(f => f.ForStartupAsync(s, default)));
        Assert.True((await Decide(investor, first, true, true)).IsFailure);
        Assert.True((await Decide(founder, first, true)).IsFailure);
        Assert.True((await Run(f => f.OpenEvidenceAsync(outsider, s, i, first, default))).IsFailure);
        Assert.True((await Run(f => f.OpenEvidenceAsync(team, s, i, first, default))).IsFailure);
        Assert.True((await Decide(founder, first, true, true)).IsFailure);
        using var pdf = (await Run(f => f.OpenEvidenceAsync(founder, s, i, first, default))).Value!;
        Assert.NotNull(pdf);
        Assert.True((await Decide(founder, first, true, true)).IsSuccess);
        Assert.Empty(await Run(f => f.ForInvestorAsync(i, default)));
        Assert.True((await Run(f => f.PublicationConsentAsync(founder, s, i, first, true, true, default))).IsSuccess);
        Assert.Empty(await Run(f => f.ForInvestorAsync(i, default)));
        Assert.True((await Run(f => f.PublicationConsentAsync(investor, s, i, first, true, false, default))).IsSuccess);
        Assert.Null(Assert.Single(await Run(f => f.ForInvestorAsync(i, default))).AmountBdt);
        var state = (await Run(f => f.GetAsync(founder, s, i, default))).Value!.Sharing!;
        Assert.True(state.Listed);
        Assert.True(state.Mine.Amount);
        Assert.False(state.Other.Amount);
        Assert.False(state.AmountVisible);
        Assert.True((await Run(f => f.PublicationConsentAsync(investor, s, i, first, true, false, default))).IsSuccess);
        Assert.Equal(2, await h.Db(db => db.AdminAudit.CountAsync(a => a.Action == "Investment publication consent" && a.Target == $"investment:{first}")));
        Assert.True((await Run(f => f.PublicationConsentAsync(investor, s, i, first, true, true, default))).IsSuccess);
        var published = Assert.Single(await Run(f => f.ForInvestorAsync(i, default)));
        Assert.Equal(published, Assert.Single(await Run(f => f.ForStartupAsync(s, default))));
        Assert.Equal(140000.25m, published.AmountBdt);
        Assert.True(published.DocumentReviewed);

        Assert.True((await Propose(founder, 0, 200000m)).IsFailure);
        Assert.True((await Propose(founder, first, 200000m)).IsSuccess);
        Assert.Equal(published, Assert.Single(await Run(f => f.ForStartupAsync(s, default))));
        var second = await Latest();
        Assert.True((await Decide(investor, second, false)).IsSuccess);
        Assert.True((await Decide(investor, second, true)).IsFailure);
        Assert.Equal(published, Assert.Single(await Run(f => f.ForInvestorAsync(i, default))));

        Assert.True((await Propose(founder, second, 180000m)).IsSuccess);
        Assert.True((await Decide(investor, await Latest(), true)).IsSuccess);
        var third = await Latest();
        Assert.True((await Run(f => f.PublicationConsentAsync(founder, s, i, first, false, false, default))).IsFailure);
        var updated = (await Run(f => f.GetAsync(founder, s, i, default))).Value!.Sharing!;
        Assert.False(updated.Mine.Saved);
        Assert.False(updated.Other.Saved);
        Assert.Empty(await Run(f => f.ForStartupAsync(s, default)));
        Assert.True((await Run(f => f.PublicationConsentAsync(founder, s, i, third, true, true, default))).IsSuccess);
        Assert.True((await Run(f => f.PublicationConsentAsync(investor, s, i, third, true, true, default))).IsSuccess);
        var corrected = Assert.Single(await Run(f => f.ForStartupAsync(s, default)));
        Assert.Equal(180000m, corrected.AmountBdt);
        Assert.False(corrected.DocumentReviewed);
    }
}

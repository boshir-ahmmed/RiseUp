using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Connections;
using RiseUp.Facade.Common;
using RiseUp.Facade.Investments;
using RiseUp.Framework.Results;
using RiseUp.Web.UI.Infrastructure;

namespace RiseUp.Facade.Tests;

public class FundingTests
{
    private static Task<TestHost> Demo(IPaymentGateway? gateway = null, decimal cap = 500000) =>
        TestHost.CreateAsync(configure: services =>
        {
            services.AddSingleton(new FundingOptions(true, cap));
            services.AddSingleton<IFundingProtector>(new FundingProtector(new EphemeralDataProtectionProvider()));
            if (gateway != null) services.AddSingleton(gateway);
        });

    [Fact]
    public async Task PaymentRequiresCurrentBusinessAndAffiliationEvenAfterAcceptance()
    {
        var gateway = new Hosted();
        await using var host = await Demo(gateway);
        var investor = await host.Investor();
        var founder = await host.Founder();
        var now = host.Clock.UtcNow;
        var terms = new FundingTerms(10000m, "A-1", DateOnly.FromDateTime(now), "Fleet", Guid.NewGuid(), Declared: true, InvestmentType: "Equity", Round: "Seed");
        Task<T> Run<T>(Func<IFundingFacade, Task<T>> action) => host.Run(action);
        var id = (await Run(x => x.StartAsync(investor, 1, 1, terms, default))).Value;
        Task<FundingCase> Read() => host.Db(db => db.FundingCases.SingleAsync());
        var v = (await Read()).Version;
        Assert.True((await Run(x => x.ActAsync(founder, id, new(v, "accept", Declared: true), null, default))).IsSuccess);
        v = (await Read()).Version;
        async Task Denied()
        {
            Assert.False((await Run(x => x.CheckoutAsync(investor, id, v, null, default))).IsSuccess);
            Assert.False((await Run(x => x.ActAsync(investor, id, new(v, "bank"), null, default))).IsSuccess);
            Assert.Equal(v, (await Read()).Version);
            Assert.Equal(0, gateway.Calls);
        }
        await Denied();
        await host.Db(FundingFixture.VerifyAsync);
        await host.Db(async db =>
        {
            var inv = await db.InvestorProfiles.SingleAsync(x => x.Id == 1);
            db.Add(new RiseUp.Entities.Verification.ProfileEvidence
            {
                InvestorId = inv.Id, AccountId = inv.AccountId, Label = inv.Affiliation,
                Approved = true, AwaitingReview = false, ApprovedAtUtc = now, ExpiresAtUtc = now.AddMinutes(1)
            });
            return await db.SaveChangesAsync();
        });
        Assert.True((await Run(x => x.GetAsync(investor, id, default))).Value!.GatewayAllowed);
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        await Denied();
        Assert.True((await Run(x => x.ActAsync(investor, id, new(v, "cancel"), null, default))).IsSuccess);
        Assert.False((await Run(x => x.StartAsync(investor, 1, 1, terms with { RequestKey = Guid.NewGuid() }, default))).IsSuccess);
    }

    [Fact]
    public async Task SharedTransfersCountOnceAndNeverPublishOldPreviewConsent()
    {
        await using var host = await Demo();
        await host.Db(FundingFixture.VerifyAsync);
        var investor = await host.Investor();
        var founder = await host.Founder();
        var finance = await host.Admin("finance");
        var date = DateOnly.FromDateTime(host.Clock.UtcNow);
        Task<T> Run<T>(Func<IFundingFacade, Task<T>> action) => host.Run(action);
        Task<IReadOnlyList<PublishedInvestment>> Portfolio() =>
            host.Run<IInvestmentFacade, IReadOnlyList<PublishedInvestment>>(x => x.ForInvestorAsync(1, default));
        var originalId = 0;
        var file = "%PDF-1.7 fictional agreement"u8.ToArray();
        var outsider = await host.Imran();
        foreach (var amount in new[] { 300000, 1200000 })
        {
            var terms = new FundingTerms(amount, "D-01", date, "Fleet", Guid.NewGuid(), Declared: true, InvestmentType: "Equity", Round: "Seed");
            int id;
            if (originalId == 0)
            {
                var invalid = await Run(x => x.StartAsync(investor, 1, 1, terms with { AgreementTotal = 10m }, default));
                Assert.False(invalid.IsSuccess);
                id = originalId = (await Run(x => x.StartAsync(investor, 1, 1, terms with { AgreementTotal = 1500000m }, default, file))).Value;
                var pdf = await host.Db(db => db.FundingEvents.Where(e => e.FundingCaseId == id && e.Fingerprint != null).Select(e => e.Id).SingleAsync());
                Assert.Equal(file, (await Run(x => x.OpenAsync(founder, id, pdf, default))).Value);
                Assert.False((await Run(x => x.OpenAsync(finance, id, pdf, default))).IsSuccess);
            }
            else
            {
                var key = Guid.NewGuid();
                Task<Result<int>> Next(Actor who, decimal bdt) => Run(x => x.InstallmentAsync(who, originalId, bdt, key, true, default));
                Assert.False((await Next(founder, amount)).IsSuccess);
                Assert.False((await Next(investor, amount + 0.01m)).IsSuccess);
                var result = await Next(investor, amount);
                Assert.True(result.IsSuccess, result.Error.Message);
                id = result.Value;
                Assert.False((await Next(investor, amount)).IsSuccess);
                var room = (await Run(x => x.GetAsync(investor, id, default))).Value!;
                Assert.Equal(0, room.Remaining);
                Assert.Null(room.Case.Contract!.PaymentDue);
                var originalFile = Assert.IsType<int>(room.AgreementFileId);
                Assert.Equal(file, (await Run(x => x.OpenAsync(founder, id, originalFile, default))).Value);
                Assert.False((await Run(x => x.OpenAsync(outsider, id, originalFile, default))).IsSuccess);
                Assert.False((await Run(x => x.OpenAsync(finance, id, originalFile, default))).IsSuccess);
                Assert.Equal(1, await host.Db(db => db.FundingEvents.CountAsync(e => e.Fingerprint != null)));
            }
            async Task Act(Actor actor, string command)
            {
                var v = await host.Db(db => db.FundingCases.Where(x => x.Id == id).Select(x => x.Version).SingleAsync());
                var input = new FundingAction(v, command, "Demo", $"REF-{id}", date, amount, true, true, true, Declared: true);
                var result = await Run(x => x.ActAsync(actor, id, input, null, default));
                Assert.True(result.IsSuccess, result.Error.Message);
            }
            await Act(founder, "accept");
            await Act(investor, "bank");
            await Act(investor, "receipt");
            await Act(founder, "deposit");
            await Act(finance, "claim");
            await Act(finance, "match");
            await Act(investor, "agree");
            await Act(founder, "confirm");
            await host.Db(async db =>
            {
                var f = await db.FundingCases.SingleAsync(x => x.Id == id);
                f.SenderLists = f.FounderLists = f.SenderDiscloses = f.FounderDiscloses = true;
                return await db.SaveChangesAsync();
            });
            await Act(founder, "visibility");
            if (amount == 300000) Assert.Empty(await Portfolio());
            else Assert.Equal(300000m, Assert.Single(await Portfolio()).AmountBdt);
            await Act(investor, "visibility");
        }
        var shared = Assert.Single(await Portfolio());
        Assert.Equal(2, shared.SimulatedTransfers);
        Assert.Equal(2, shared.History!.Count);
        Assert.Equal(1500000m, shared.History.Sum(x => x.AmountBdt));
        Assert.Equal(1500000m, shared.AmountBdt);
        var last = await host.Db(db => db.FundingCases.MaxAsync(f => f.Id));
        async Task Decide(Actor who, string cmd, decimal? amount = null, bool disclose = false)
        {
            var v = await host.Db(db => db.FundingCases.Where(f => f.Id == last).Select(f => f.Version).SingleAsync());
            var action = new FundingAction(v, cmd, "Demo discrepancy", Amount: amount, List: true, Disclose: disclose);
            var result = await Run(x => x.ActAsync(who, last, action, null, default));
            Assert.True(result.IsSuccess, result.Error.Message);
        }
        await Decide(investor, "challenge");
        Assert.Equal(300000m, Assert.Single(await Portfolio()).AmountBdt);
        await Decide(finance, "claim");
        await Decide(finance, "release");
        await Decide(finance, "claim");
        await Decide(finance, "refund");
        await Decide(founder, "appeal");
        await Decide(finance, "claim");
        await Decide(finance, "uphold");
        Assert.Equal(300000m, Assert.Single(await Portfolio()).AmountBdt);
        var connection = await host.Db(db => db.FundingCases.Select(f => f.ConnectionId).FirstAsync());
        Assert.Equal(150000000, await host.Run<IFundingRepository, long>(x => x.PreviousAsync(connection, default)));
        await Decide(investor, "challenge");
        await Decide(finance, "claim");
        var version = await host.Db(db => db.FundingCases.Where(x => x.Id == last).Select(x => x.Version).SingleAsync());
        Task<Result> Refund(Actor actor, decimal amount) =>
            Run(x => x.ActAsync(actor, last, new(version, "partial-refund", "Duplicate portion", Amount: amount), null, default));
        Assert.False((await Refund(investor, 1)).IsSuccess);
        foreach (var invalid in new[] { 0, -1, 0.001m, 1200000, 1200001 })
            Assert.False((await Refund(finance, invalid)).IsSuccess);
        Assert.True((await Refund(finance, 100000.25m)).IsSuccess);
        Assert.False((await Refund(finance, 100000.25m)).IsSuccess);
        Assert.Equal(139999975L, await host.Run<IFundingRepository, long>(x => x.PreviousAsync(connection, default)));
        Assert.Equal(0, (await Run(x => x.GetAsync(investor, last, default))).Value!.Remaining);
        Assert.Equal(300000m, Assert.Single(await Portfolio()).AmountBdt);
        await Decide(investor, "visibility", disclose: true);
        await Decide(founder, "visibility");
        Assert.Null(Assert.Single(await Portfolio()).AmountBdt);
        Assert.Equal(300000m, FundingSummary.DisclosedTotal(await Portfolio()));
        await Decide(founder, "visibility", disclose: true);
        Assert.Equal(1399999.75m, Assert.Single(await Portfolio()).AmountBdt);
        await Decide(founder, "challenge");
        await Decide(finance, "claim");
        await Decide(finance, "partial-refund", 1);
        async Task<FundingSummary> Totals() => FundingSummary.From(await host.Db(db => db.FundingCases.ToListAsync()));
        Assert.Equal(1399998.75m, (await Totals()).Net);
        Assert.Equal(100001.25m, (await Totals()).Returned);
        await Decide(founder, "challenge");
        await Decide(finance, "claim");
        await Decide(finance, "refund");
        Assert.Equal(1200000m, (await Totals()).Returned);
        Assert.Equal(300000m, (await Totals()).Net);
    }

    [Fact]
    public async Task DelayedSuccessAfterRetryAndSwitchToBankIsReviewedOnce()
    {
        var gateway = new Hosted { Outcome = ProviderOutcome.Failed };
        await using var host = await Demo(gateway);
        await host.Db(FundingFixture.VerifyAsync);
        var investor = await host.Investor();
        var founder = await host.Founder();
        var finance = await host.Admin("finance");
        Task<T> Run<T>(Func<IFundingFacade, Task<T>> action) => host.Run(action);
        var terms = new FundingTerms(500000, "D-01", DateOnly.FromDateTime(host.Clock.UtcNow), "Test", Guid.NewGuid(), Declared: true, InvestmentType: "Equity", Round: "Seed");
        var pdf = "%PDF-1.7 fictional agreement"u8.ToArray();
        var id = (await Run(x => x.StartAsync(investor, 1, 1, terms, default, pdf))).Value;
        var file = (await Run(x => x.GetAsync(founder, id, default))).Value!.AgreementFileId!.Value;
        Task<Result<byte[]>> Open(Actor who) => Run(x => x.OpenAsync(who, id, file, default));
        Task<FundingCase> Read() => host.Db(db => db.FundingCases.Include(x => x.Attempts).SingleAsync());
        async Task Act(Actor actor, string command, int? attempt = null)
        {
            var input = new FundingAction((await Read()).Version, command, "Test result reviewed", Declared: true, AttemptId: attempt);
            var result = await Run(x => x.ActAsync(actor, id, input, null, default));
            Assert.True(result.IsSuccess, result.Error.Message);
        }
        await Act(founder, "accept");
        var orders = new HashSet<string>();
        for (int i = 0; i < 2; i++)
        {
            var v = (await Read()).Version;
            Assert.True((await Run(x => x.CheckoutAsync(investor, id, v, null, default))).IsSuccess);
            Assert.True(orders.Add(gateway.Order));
            Assert.True((await Run(x => x.ReconcileAsync(gateway.Order, default))).IsSuccess);
        }
        await Act(investor, "bank");
        gateway.Order = orders.First();
        gateway.Outcome = ProviderOutcome.Paid;
        for (int i = 0; i < 2; i++)
            Assert.True((await Run(x => x.ReconcileAsync(gateway.Order, default))).IsSuccess);
        var f = await Read();
        Assert.Equal(FundingStatus.BankProof, f.Stage);
        Assert.Null(f.OrderNumber);
        Assert.Equal(2, f.Attempts.Count);
        Assert.Single(f.Attempts, x => x.Status == AttemptStatus.Review);
        Assert.Single((await Run(x => x.ListAsync(finance, default))).Value!);
        Assert.False((await Run(x => x.GetAsync(investor, id, default))).Value!.PaymentAllowed);
        await Act(finance, "claim");
        gateway.Order = orders.Last();
        Assert.True((await Run(x => x.ReconcileAsync(gateway.Order, default))).IsSuccess);
        var first = f.Attempts.Single(x => x.Status == AttemptStatus.Review);
        var invalid = new FundingAction((await Read()).Version, "resolve-attempt", "Unknown order", AttemptId: -1);
        Assert.False((await Run(x => x.ActAsync(finance, id, invalid, null, default))).IsSuccess);
        await Act(finance, "resolve-attempt", first.Id);
        Assert.False((await Run(x => x.GetAsync(investor, id, default))).Value!.PaymentAllowed);
        Assert.Single((await Read()).Attempts, x => x.Status == AttemptStatus.Resolved);
        Assert.Equal(first.OrderNumber, await host.Db(db => db.FundingEvents
            .Where(e => e.Action == FundingCase.GatewayReviewed).Select(e => e.Reference).SingleAsync()));
        await Act(investor, "cancel");
        var replacement = terms with { RequestKey = Guid.NewGuid() };
        Task<Result<int>> Restart() => Run(x => x.StartAsync(investor, 1, 1, replacement, default));
        Assert.False((await Restart()).IsSuccess);
        host.Clock.Advance(TimeSpan.FromDays(3));
        await Run(async x => { await x.ProcessDeadlinesAsync(default); return true; });
        var closed = await Read();
        Assert.Null(closed.ReviewerId);
        Assert.Equal(FundingStatus.Closed, closed.Stage);
        await Act(finance, "claim");
        Assert.Equal(pdf, (await Open(finance)).Value);
        await Act(finance, "resolve-attempt", closed.Attempts.Single(x => x.Status == AttemptStatus.Review).Id);
        Assert.Null((await Read()).ReconciliationDueUtc);
        Assert.All((await Read()).Attempts, x => Assert.Equal(AttemptStatus.Resolved, x.Status));
        Assert.Equal(2, await host.Db(db => db.FundingEvents.CountAsync(e => e.Action == "Earlier checkout requires review")));
        Assert.Null((await Read()).ReviewerId);
        Assert.False((await Open(finance)).IsSuccess);
        Assert.Empty((await Run(x => x.ListAsync(finance, default))).Value!);
        // Older databases can still contain a completed assignment.
        await host.Db(async db =>
        {
            (await db.FundingCases.SingleAsync()).ReviewerId = finance.AccountId;
            return await db.SaveChangesAsync();
        });
        Assert.False((await Open(finance)).IsSuccess);
        Assert.Equal(pdf, (await Open(founder)).Value);
        Assert.True((await Restart()).IsSuccess);
    }

    [Fact]
    public async Task LatePaymentOnClosedCaseBlocksAlreadyAcceptedReplacementUntilResolved()
    {
        var gateway = new Hosted { Outcome = ProviderOutcome.Failed };
        await using var host = await Demo(gateway);
        await host.Db(FundingFixture.VerifyAsync);
        var investor = await host.Investor();
        var founder = await host.Founder();
        var finance = await host.Admin("finance");
        Task<T> Run<T>(Func<IFundingFacade, Task<T>> action) => host.Run(action);
        async Task<FundingRoom> Read(int id) => (await Run(x => x.GetAsync(investor, id, default))).Value!;
        async Task<Result> Act(Actor who, int id, string command, int? attempt = null)
        {
            var input = new FundingAction((await Read(id)).Case.Version, command, "Demo review", Declared: true, AttemptId: attempt);
            return await Run(x => x.ActAsync(who, id, input, null, default));
        }
        async Task<int> Accept()
        {
            var terms = new FundingTerms(500000, "D-01", DateOnly.FromDateTime(host.Clock.UtcNow), "Test", Guid.NewGuid(), true, "Equity", "Seed");
            var id = (await Run(x => x.StartAsync(investor, 1, 1, terms, default))).Value;
            Assert.True((await Act(founder, id, "accept")).IsSuccess);
            return id;
        }
        var first = await Accept();
        var v = (await Read(first)).Case.Version;
        Assert.True((await Run(x => x.CheckoutAsync(investor, first, v, null, default))).IsSuccess);
        Assert.True((await Run(x => x.ReconcileAsync(gateway.Order, default))).IsSuccess);
        Assert.True((await Act(investor, first, "cancel")).IsSuccess);
        var next = await Accept();
        var version = (await Read(next)).Case.Version;
        Task<Result<string>> Checkout() => Run(x => x.CheckoutAsync(investor, next, version, null, default));
        gateway.Outcome = ProviderOutcome.Paid;
        Assert.True((await Run(x => x.ReconcileAsync(gateway.Order, default))).IsSuccess);
        var blocked = await Read(next);
        Assert.True(blocked.OtherGatewayReview);
        Assert.False(blocked.NeedsReconciliation);
        Assert.False(blocked.PaymentAllowed);
        Assert.False((await Checkout()).IsSuccess);
        Assert.False((await Act(investor, next, "bank")).IsSuccess);
        Assert.Equal(1, gateway.Calls);
        Assert.Empty((await Read(next)).Case.Attempts);
        Assert.True((await Act(finance, first, "claim")).IsSuccess);
        var attempt = Assert.Single((await Read(first)).Case.Attempts);
        Assert.True((await Act(finance, first, "resolve-attempt", attempt.Id)).IsSuccess);
        Assert.True((await Checkout()).IsSuccess);
        Assert.Equal(2, gateway.Calls);
    }

    [Fact]
    public async Task ClosedMatchReleasesItsReferenceButKeepsBothEvidenceEvents()
    {
        await using var host = await Demo();
        await host.Db(FundingFixture.VerifyAsync);
        var investor = await host.Investor();
        var founder = await host.Founder();
        var finance = await host.Admin("finance");
        var date = DateOnly.FromDateTime(host.Clock.UtcNow);
        Task<T> Run<T>(Func<IFundingFacade, Task<T>> action) => host.Run(action);
        for (var round = 0; round < 2; round++)
        {
            var terms = new FundingTerms(500, "G-02", date, "Trial", Guid.NewGuid(), true, "Grant", "Seed");
            var id = (await Run(x => x.StartAsync(investor, 1, 1, terms, default))).Value;
            Task<FundingCase> Read() => host.Db(db => db.FundingCases.Include(x => x.Events).SingleAsync(x => x.Id == id));
            async Task Act(Actor who, string command)
            {
                var action = new FundingAction((await Read()).Version, command, "Test", "RT-1003", date, 500, Sample: true, Declared: true);
                var result = await Run(x => x.ActAsync(who, id, action, null, default));
                Assert.True(result.IsSuccess, result.Error.Message);
            }
            await Act(founder, "accept");
            await Act(investor, "bank");
            await Act(investor, "receipt");
            await Act(founder, "deposit");
            await Act(finance, "claim");
            await Act(finance, "match");
            Assert.Equal("RT-1003", (await Read()).MatchedReference);
            if (round == 1) break;
            await Act(investor, "issue");
            await Act(finance, "reject");
            Assert.Null((await Read()).MatchedReference);
            Assert.Equal(2, (await Read()).Events.Count(x => x.Reference == "RT-1003"));
        }
    }

    [Fact]
    public async Task DeadlinesExpireOnlyUnusedTermsAndEscalateSubmittedEvidence()
    {
        await using var host = await Demo();
        await host.Db(FundingFixture.VerifyAsync);
        var investor = await host.Investor();
        var founder = await host.Founder();
        var finance = await host.Admin("finance");
        Task<T> Run<T>(Func<IFundingFacade, Task<T>> action) => host.Run(action);
        var terms = new FundingTerms(100m, "G1", DateOnly.FromDateTime(host.Clock.UtcNow), "Test", Guid.NewGuid(), true, InvestmentType: "Equity", Round: "Seed");
        async Task Tick() => await Run(async x => { await x.ProcessDeadlinesAsync(default); return true; });
        var id = (await Run(x => x.StartAsync(investor, 1, 1, terms, default))).Value;
        Task<FundingCase> Read() => host.Db(db => db.FundingCases.SingleAsync(x => x.Id == id));
        host.Clock.Advance(TimeSpan.FromDays(7) - TimeSpan.FromSeconds(1));
        await Tick();
        Assert.True((await Read()).Active);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await Tick();
        await Tick();
        Assert.Equal(FundingStatus.Closed, (await Read()).Stage);
        id = (await Run(x => x.StartAsync(investor, 1, 1, terms with { RequestKey = Guid.NewGuid() }, default))).Value;
        foreach (var (who, cmd) in new[] { (founder, "accept"), (investor, "bank"), (investor, "receipt") })
        {
            var action = new FundingAction((await Read()).Version, cmd, null, "AB-1", terms.AgreedOn, 100m, Sample: true, Declared: true);
            Assert.True((await Run(x => x.ActAsync(who, id, action, null, default))).IsSuccess);
        }
        host.Clock.Advance(TimeSpan.FromDays(3));
        await Tick();
        Assert.Equal(FundingStatus.Hold, (await Read()).Stage);
        var v = (await Read()).Version;
        Assert.True((await Run(x => x.ActAsync(finance, id, new(v, "claim"), null, default))).IsSuccess);
        host.Clock.Advance(TimeSpan.FromDays(3));
        await Tick();
        Assert.Null((await Read()).ReviewerId);
        Assert.True((await Read()).Active);
    }

    [Fact]
    public void FundingSummaryExcludesReceiptsDisputesAndRefundsFromProgress()
    {
        FundingCase Transfer(FundingStatus stage, long amount) => new() { Stage = stage, AmountPaisa = amount * 100, ConnectionId = 1 };
        var summary = FundingSummary.From([
            Transfer(FundingStatus.Confirmed, 300000), Transfer(FundingStatus.Confirmed, 1200000),
            Transfer(FundingStatus.Refunded, 100000), Transfer(FundingStatus.Reversed, 100000),
            Transfer(FundingStatus.TestValidated, 500000), Transfer(FundingStatus.Disputed, 250000),
            Transfer(FundingStatus.Choose, 450000), Transfer(FundingStatus.Review, 10000)
        ], 5000000);
        Assert.Equal(1500000m, summary.Net);
        Assert.Equal(3500000m, summary.Remaining);
        Assert.Equal(30m, summary.Percent);
        Assert.Equal(1, summary.Partners);
        Assert.Equal(2, summary.Confirmations);
        Assert.Equal(200000m, summary.Returned);
        Assert.Equal(250000m, summary.DisputedAmount);
        Assert.Equal(450000m, summary.Committed);
        Assert.Equal(10000m, summary.Pending);
    }

    [Fact]
    public async Task EligibilityTracksRenewalAndChecklistChangesOnAnOpenCase()
    {
        await using var host = await Demo();
        await host.Db(FundingFixture.VerifyAsync);
        var investor = await host.Investor();
        var founder = await host.Founder();
        Task<T> Run<T>(Func<IFundingFacade, Task<T>> action) => host.Run(action);
        var terms = new FundingTerms(1500m, "D-02", DateOnly.FromDateTime(host.Clock.UtcNow), "Test agreement",
            Guid.NewGuid(), true, "Grant", "Other");
        var id = (await Run(x => x.StartAsync(investor, 1, 1, terms, default))).Value;
        async Task<FundingRoom> Read() => (await Run(x => x.GetAsync(investor, id, default))).Value!;
        var version = (await Read()).Case.Version;
        Assert.True((await Run(x => x.ActAsync(founder, id, new(version, "accept", Declared: true), null, default))).IsSuccess);
        Assert.True((await Read()).PaymentAllowed);
        async Task ChangeExpiry(DateTime cutoff) => await host.Db(async db =>
        {
            var evidence = await db.Set<RiseUp.Entities.Verification.ProfileEvidence>()
                .Where(e => e.StartupId == 1 && e.Required).OrderBy(e => e.Id).FirstAsync();
            evidence.ExpiresAtUtc = cutoff;
            return await db.SaveChangesAsync();
        });
        await ChangeExpiry(host.Clock.UtcNow);
        var paused = await Read();
        Assert.False(paused.PaymentAllowed);
        Assert.False((await Run(x => x.ActAsync(investor, id, new(paused.Case.Version, "bank"), null, default))).IsSuccess);
        await ChangeExpiry(host.Clock.UtcNow.AddDays(1));
        Assert.True((await Read()).PaymentAllowed);
        await host.Db(async db =>
        {
            (await db.Startups.SingleAsync(x => x.Id == 1)).BusinessChecklistFingerprint = null;
            return await db.SaveChangesAsync();
        });
        Assert.False((await Read()).PaymentAllowed);
        Assert.Equal(paused.Case.Version, (await Read()).Case.Version);
    }

    [Fact]
    public async Task DashboardUsesIndependentReferencesAndEscalatesThirdMismatch()
    {
        await using var host = await Demo();
        await host.Db(FundingFixture.VerifyAsync);
        var investor = await host.Investor();
        var founder = await host.Founder();
        var finance = await host.Admin("finance");
        var day = DateOnly.FromDateTime(host.Clock.UtcNow);
        Task<T> Run<T>(Func<IFundingFacade, Task<T>> action) => host.Run(action);
        Task<Result<FundingDashboard>> Home(Actor who) => Run(x => x.DashboardAsync(who, default));
        Assert.False((await Home(await host.Team())).IsSuccess);
        Assert.False((await Home(finance with { MfaSatisfied = false })).IsSuccess);
        Assert.Contains((await Home(investor)).Value!.Connections, x => x.StartupId == 1);
        var terms = new FundingTerms(1000, null, day, "Fleet", Guid.NewGuid(), true, "Grant", "Seed", day.AddDays(1));
        int id = (await Run(x => x.StartAsync(investor, 1, 1, terms, default))).Value;
        async Task<FundingRow> Row(Actor who) => Assert.Single((await Home(who)).Value!.Rows);
        var offer = await Row(founder);
        Assert.StartsWith("AG-", offer.Case.Agreement);
        Assert.True(offer.MyTurn);
        Assert.False((await Row(investor)).MyTurn);
        Assert.Empty((await Home(await host.Imran())).Value!.History);
        async Task Act(Actor who, string command, string reference = "WRONG")
        {
            var input = new FundingAction((await Row(who)).Case.Version, command, "Reason", reference, day, 1000, Sample: true, Declared: true);
            var result = await Run(x => x.ActAsync(who, id, input, null, default));
            Assert.True(result.IsSuccess, result.Error.Message);
        }
        await Act(founder, "accept");
        await Act(investor, "bank");
        await Act(investor, "receipt", "SECRET-112");
        await Act(founder, "deposit");
        Assert.Equal(FundingStatus.CorrectFounder, (await Row(founder)).Case.Stage);
        Assert.False((await Run(x => x.GetAsync(founder, id, default))).Value!.CanReadDebit);
        await Act(founder, "deposit", "WRONG2");
        await Act(founder, "recheck");
        Assert.True((await Row(investor)).MyTurn);
        await Act(investor, "receipt", "SECRET-112");
        var held = await Row(finance);
        Assert.Equal(FundingStatus.Hold, held.Case.Stage);
        Assert.True(held.Matches("claim", null, null, null));
        Assert.False(held.Matches("late", null, null, null));
        Assert.True((held with { Overdue = true }).Matches("late", null, null, null));
        await Act(finance, "claim");
        var claimed = await Row(finance);
        Assert.False(claimed.Matches("claim", null, null, null));
        Assert.True(claimed.Matches("mine", null, null, null));
        await Act(finance, "reject");
        Assert.Empty((await Home(finance)).Value!.Rows);
        Assert.Single((await Home(finance)).Value!.History);
        Assert.False((await Run(x => x.GetAsync(finance, id, default))).IsSuccess);
    }

    [Fact]
    public void DashboardKeepsHistoricBalancesAndSeparatesProposalsFromProgress()
    {
        var f = new FundingCase { AmountPaisa = 10000, PartialRefundPaisa = 2500, Stage = FundingStatus.Confirmed };
        FundingLog Log(int n, string action, long? value = null) =>
            new(n, 1, new DateTime(2026, n, 1, 12, 0, 0, DateTimeKind.Utc), action, value, null, false);
        var changes = FundingDashboard.Movements(f, [Log(1, FundingCase.ConfirmedAction), Log(2, FundingCase.DisputeOpened),
            Log(3, FundingCase.PartialRefund, 2500)]).ToArray();
        Assert.Equal(new[] { 100m, -100m, 75m }, changes.Select(x => x.Amount));
        var summary = FundingSummary.From([f, new() { AmountPaisa = 4500, Stage = FundingStatus.Terms },
            new() { AmountPaisa = 1500, Stage = FundingStatus.Deposit },
            new() { AmountPaisa = 8000, Stage = FundingStatus.GatewayPending }], 100);
        Assert.Equal(25, summary.Remaining);
        Assert.Equal(10, summary.ProjectedRemaining);
        Assert.Equal(45, summary.Proposed);
        Assert.Equal(75, summary.Net);
    }

    [Fact]
    public async Task PracticeDataIsOptInPrivateAndRepeatable()
    {
        await using var host = await TestHost.CreateAsync(new() { ["Seed:IncludeFundingExamples"] = "true" },
            services =>
            {
                services.AddSingleton(new FundingOptions(true, 500000));
                services.AddSingleton<IFundingProtector>(new FundingProtector(new EphemeralDataProtectionProvider()));
            });
        var snapshot = await host.Db(db => db.FundingCases.AsNoTracking().ToListAsync());
        Assert.NotEmpty(snapshot);
        await host.Run<RiseUp.DataAccess.Seed.DemoDataSeeder, bool>(async seed => { await seed.SeedAsync(); return true; });
        Assert.Equal(snapshot.Count, await host.Db(db => db.FundingCases.CountAsync()));
        Assert.All(snapshot, x => Assert.False(x.SenderLists || x.FounderLists));
        var investor = await host.Investor();
        var home = (await host.Run<IFundingFacade, Result<FundingDashboard>>(x => x.DashboardAsync(investor, default))).Value!;
        Assert.Equal(300000, home.Trend("month").Last().Closing);
    }

    private sealed class Hosted : IHostedPaymentGateway
    {
        public PaymentMode Mode { get; set; } = PaymentMode.HostedTest;
        public string Name => "Test";
        public string Order = "";
        public int Calls;
        public ProviderOutcome Outcome = ProviderOutcome.Pending;
        public decimal Paid = 500000;
        public Task<CheckoutSession> CreateCheckoutAsync(string orderNumber, decimal amountBdt, CheckoutCustomer customer, CancellationToken ct)
        {
            Assert.Equal("sandbox@example.com", customer.Email);
            Order = orderNumber;
            Calls++;
            return Task.FromResult(new CheckoutSession("https://sandbox.sslcommerz.com/pay", Name, true));
        }
        public Task<ProviderPayment> CheckAsync(string orderNumber, string? validationId, CancellationToken ct) =>
            Task.FromResult(new ProviderPayment(Outcome, Order, Paid, "BDT", "TEST-123", "VISA"));
    }

    [Fact]
    public async Task LegacySqliteUpgradePreservesConnectionsAndCanRepeat()
    {
        await using var host = await Demo();
        await host.Db(async db =>
        {
            var connections = await db.Connections.CountAsync();
            // Reproduce a pre-funding demo database in this fixture only.
            await db.Database.ExecuteSqlRawAsync("DROP TABLE FundingPaymentAttempts; DROP TABLE FundingDocuments; DROP TABLE FundingEvents; DROP TABLE FundingCases;");
            await db.InitializeDemoDatabaseAsync();
            await db.InitializeDemoDatabaseAsync();
            Assert.Equal(connections, await db.Connections.CountAsync());
            Assert.Empty(await db.FundingCases.ToListAsync());
            Assert.Empty(await db.FundingPaymentAttempts.ToListAsync());
            Assert.Empty(await db.FundingEvents.ToListAsync());
            Assert.Empty(await db.FundingDocuments.ToListAsync());
            return true;
        });
    }

    [Fact]
    public async Task LowerCapWinsAndMismatchedPaymentGoesOnHold()
    {
        var gateway = new Hosted { Outcome = ProviderOutcome.Paid, Paid = 9999 };
        await using var host = await Demo(gateway, 10000);
        await host.Db(FundingFixture.VerifyAsync);
        var investor = await host.Investor();
        var founder = await host.Founder();
        var date = DateOnly.FromDateTime(host.Clock.UtcNow);
        Task<T> Run<T>(Func<IFundingFacade, Task<T>> fn) => host.Run(fn);
        foreach (var amount in new[] { 10000.01m, 10000m })
        {
            var terms = new FundingTerms(amount, "A-11", date, "Sample", Guid.NewGuid(), Declared: true, InvestmentType: "Equity", Round: "Seed");
            var id = (await Run(f => f.StartAsync(investor, 1, 1, terms, default))).Value;
            Task<FundingCase> Read() => host.Db(db => db.FundingCases.SingleAsync(f => f.Id == id));
            var version = (await Read()).Version;
            await Run(f => f.ActAsync(founder, id, new(version, "accept", Declared: true), null, default));
            version = (await Read()).Version;
            var checkout = await Run(f => f.CheckoutAsync(investor, id, version, null, default));
            if (amount > 10000)
            {
                Assert.False(checkout.IsSuccess);
                await Run(f => f.ActAsync(investor, id, new(version, "cancel"), null, default));
                continue;
            }
            Assert.True(checkout.IsSuccess);
            await Run(f => f.ReconcileAsync(gateway.Order, default));
            Assert.Equal(FundingStatus.Hold, (await Read()).Stage);
        }
    }

    [Fact]
    public async Task PrivateEvidenceCorrectionAndTwoApprovalsAreRequiredAndIsolated()
    {
        await using var host = await Demo();
        await host.Db(FundingFixture.VerifyAsync);
        var investor = await host.Investor();
        var founder = await host.Founder();
        var finance = await host.Admin("finance");
        var outsider = await host.Imran();
        var team = await host.Team();
        var date = DateOnly.FromDateTime(host.Clock.UtcNow);
        var proposal = new FundingTerms(1200000, "D-01", date, "Expansion", Guid.NewGuid(), Declared: true, InvestmentType: "Equity", Round: "Seed");
        Task<T> Run<T>(Func<IFundingFacade, Task<T>> fn) => host.Run(fn);
        Task<Result<int>> Start(FundingTerms t) => Run(x => x.StartAsync(investor, 1, 1, t, default));
        Assert.False((await Start(proposal with { Amount = 0.001m })).IsSuccess);
        Assert.False((await Start(proposal with { Round = "Invalid" })).IsSuccess);
        Assert.False((await Start(proposal with { PaymentDue = date.AddDays(-1) })).IsSuccess);
        Assert.False((await Start(proposal with { Declared = false })).IsSuccess);
        var opened = await Start(proposal);
        Assert.True(opened.IsSuccess, opened.Error.Message);
        int id = opened.Value;
        Assert.False((await Start(proposal)).IsSuccess);
        Assert.False((await Start(proposal with { RequestKey = Guid.NewGuid() })).IsSuccess);
        Task<FundingCase> Read() => host.Db(db => db.FundingCases.Include(f => f.Events).SingleAsync(f => f.Id == id));
        async Task<Result> Act(Actor who, string command, decimal amount = 1200000, byte[]? pdf = null, Guid? version = null)
        {
            var input = new FundingAction(version ?? (await Read()).Version, command, "Test reason", "RT-1001", date, amount, Sample: pdf == null, Declared: true);
            return await Run(f => f.ActAsync(who, id, input, pdf, default));
        }
        foreach (var denied in new[] { team, outsider, finance, Actor.Anonymous, await host.Admin("verify") })
            Assert.False((await Run(f => f.GetAsync(denied, id, default))).IsSuccess);
        var initial = (await Read()).Version;
        Assert.False((await Run(f => f.ActAsync(founder, id, new(initial, "accept"), null, default))).IsSuccess);
        Assert.Equal(initial, (await Read()).Version);
        Assert.False((await Act(investor, "accept")).IsSuccess);
        Assert.True((await Act(founder, "accept")).IsSuccess);
        Assert.True((await Act(investor, "bank")).IsSuccess);
        Assert.False((await Act(investor, "receipt", pdf: "not a PDF"u8.ToArray())).IsSuccess);
        var bytes = "%PDF-1.7 fictional receipt"u8.ToArray();
        Assert.True((await Act(investor, "receipt", pdf: bytes)).IsSuccess);
        var receipt = (await Read()).Events.Single(e => e.Fingerprint != null);
        Task<Result<byte[]>> Open(Actor who) => Run(f => f.OpenAsync(who, id, receipt.Id, default));
        Assert.Equal(bytes, (await Open(investor)).Value);
        Assert.False((await Open(founder)).IsSuccess);
        Assert.NotEqual(bytes, await host.Db(db => db.FundingDocuments.Select(d => d.ProtectedPdf).SingleAsync()));
        Assert.True((await Act(founder, "deposit", 1199000)).IsSuccess);
        Assert.Equal(FundingStatus.Hold, (await Read()).Stage);
        Assert.False((await Open(finance)).IsSuccess);
        Assert.False((await Act(finance with { MfaSatisfied = false }, "claim")).IsSuccess);
        Assert.True((await Act(finance, "claim")).IsSuccess);
        Assert.False((await Act(finance, "match")).IsSuccess);
        Assert.True((await Act(finance, "fix-credit")).IsSuccess);
        Assert.True((await Act(founder, "deposit")).IsSuccess);
        Assert.False((await Act(finance, "match")).IsSuccess);
        Assert.Equal(bytes, (await Open(finance)).Value);
        Assert.True((await Act(finance, "match")).IsSuccess);
        Assert.False((await Act(founder, "confirm")).IsSuccess);
        Assert.True((await Act(investor, "agree")).IsSuccess);
        var version = (await Read()).Version;
        Assert.True((await Act(founder, "confirm")).IsSuccess);
        Assert.False((await Act(founder, "confirm", version: version)).IsSuccess);
        Assert.Equal(FundingStatus.Confirmed, (await Read()).Stage);
        Assert.False((await Open(finance)).IsSuccess);
        Assert.Equal(8, await host.Db(db => db.AdminAudit.CountAsync(a => a.Action == "Funding declaration v1")));
        Assert.Equal(0, await host.Db(db => db.InvestmentRevisions.CountAsync()));
        id = (await Start(proposal with { RequestKey = Guid.NewGuid() })).Value;
        Assert.Equal(120000000L, (await Read()).PriorPaisa);
        await Act(founder, "accept");
        await Act(investor, "bank");
        await Act(investor, "receipt");
        Assert.Equal(FundingStatus.Hold, (await Read()).Stage);
    }

    [Fact]
    public async Task OnlyServerMatchedSandboxPaymentCanCompleteAndRetriesDoNotCreditWallet()
    {
        var gateway = new Hosted();
        await using var host = await Demo(gateway);
        await host.Db(FundingFixture.VerifyAsync);
        var investor = await host.Investor();
        var founder = await host.Founder();
        var date = DateOnly.FromDateTime(host.Clock.UtcNow);
        Task<T> Run<T>(Func<IFundingFacade, Task<T>> fn) => host.Run(fn);
        Task<int> Ledger() => host.Db(db => db.TokenLedger.CountAsync());
        int before = await Ledger();
        int existingOrders = await host.Db(db => db.PaymentOrders.CountAsync());
        foreach (var amount in new[] { 9.99m, 500000.01m, 500000m })
        {
            var proposal = new FundingTerms(amount, "A-9", date, "Fleet", Guid.NewGuid(), Declared: true, InvestmentType: "Equity", Round: "Seed");
            var id = (await Run(f => f.StartAsync(investor, 1, 1, proposal, default))).Value;
            Task<FundingCase> Read() => host.Db(db => db.FundingCases.SingleAsync(f => f.Id == id));
            var accept = new FundingAction((await Read()).Version, "accept", Declared: true);
            Assert.True((await Run(f => f.ActAsync(founder, id, accept, null, default))).IsSuccess);
            var version = (await Read()).Version;
            Task<Result<string>> Checkout() => Run(f => f.CheckoutAsync(investor, id, version, null, default));
            if (amount != 500000m)
            {
                Assert.False((await Checkout()).IsSuccess);
                Assert.True((await Run(f => f.ActAsync(investor, id, new(version, "cancel"), null, default))).IsSuccess);
                continue;
            }
            gateway.Mode = PaymentMode.Live;
            Assert.False((await Checkout()).IsSuccess);
            gateway.Mode = PaymentMode.HostedTest;
            Assert.True((await Checkout()).IsSuccess);
            Assert.False((await Checkout()).IsSuccess);
            Assert.Equal(1, gateway.Calls);
            Task<Result> Check() => Run(f => f.ReconcileAsync(gateway.Order, default));
            await Check();
            Assert.Equal(FundingStatus.GatewayPending, (await Read()).Stage);
            gateway.Outcome = ProviderOutcome.Paid;
            Assert.True((await Check()).IsSuccess);
            Assert.True((await Check()).IsSuccess);
            Assert.Equal(FundingStatus.TestValidated, (await Read()).Stage);
            Assert.Equal(1, await host.Db(db => db.FundingEvents.CountAsync(e => e.Action == "Test payment validated")));
            Assert.Equal(before, await Ledger());
            Assert.Equal(existingOrders, await host.Db(db => db.PaymentOrders.CountAsync()));
        }
    }
}

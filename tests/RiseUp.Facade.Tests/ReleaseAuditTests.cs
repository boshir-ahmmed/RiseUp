using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using RiseUp.AI;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Payments;
using RiseUp.Entities.Verification;
using RiseUp.Facade.Common;
using RiseUp.Facade.ConfidentialDocuments;
using RiseUp.Facade.ConnectionRequests;
using RiseUp.Facade.Moderation;
using RiseUp.Facade.Payments;
using RiseUp.Facade.Startups;
using RiseUp.Facade.Verification;
using RiseUp.Facade.Wallets;
using RiseUp.Framework;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public class ReleaseAuditTests
{
    private sealed class Reviewer(string json) : HttpMessageHandler
    {
        public string? Body { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("Bearer fixture", request.Headers.Authorization?.ToString());
            Body = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(json) };
        }
    }

    [Theory]
    [InlineData("""{"decision":"approve","modelVersion":"r1"}""", SafetyOutcome.Approve)]
    [InlineData("""{"decision":"reject","modelVersion":"r1","reasonCode":"claims"}""", SafetyOutcome.Reject)]
    [InlineData("""{"decision":"approve"}""", SafetyOutcome.Unavailable)]
    [InlineData("""{"decision":"reject","decision":"approve","modelVersion":"r1"}""", SafetyOutcome.Unavailable)]
    [InlineData("""{"decision":"unknown","modelVersion":"r1"}""", SafetyOutcome.Unavailable)]
    [InlineData("invalid", SafetyOutcome.Unavailable)]
    public async Task OnlyExplicitReviewDecisionsAreUsed(string response, SafetyOutcome outcome)
    {
        var handler = new Reviewer(response);
        using var model = new HttpContentSafetyModel("https://moderation.example/review", "fixture", handler);
        Assert.Equal(SafetyOutcome.Unavailable, (await model.CheckAsync("chat", "Private message")).Outcome);
        Assert.Null(handler.Body);
        Assert.Equal(outcome, (await model.CheckAsync("pitch", "Business proposal")).Outcome);
        Assert.Equal("""{"purpose":"pitch","text":"Business proposal"}""", handler.Body);
    }

    [Fact]
    public void IncompleteProductionModerationConfigurationIsRejectedOnStartup()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["Ai:ContentSafetyProvider"] = "Http", ["Ai:ModerationEndpoint"] = "http://moderation.example/check" }).Build();
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddAi(config, isProduction: true));
    }

    private sealed class PausingReviewer : IContentSafetyModel
    {
        public Func<Task> Pause { get; set; } = null!;
        public async Task<ContentSafetyResult> CheckAsync(string purpose, string text, CancellationToken ct = default)
        {
            await Pause();
            return new(SafetyOutcome.Approve, null, "fixture");
        }
    }

    [Fact]
    public async Task AChangeDuringPitchModerationPreventsDebit()
    {
        var reviewer = new PausingReviewer();
        await using var h = await TestHost.CreateAsync(configure: services => services.AddSingleton<IContentSafetyModel>(reviewer));
        var owner = await h.Founder();
        var investor = await h.Imran();
        var before = await h.Db(db => db.TokenLedger.CountAsync());
        reviewer.Pause = () => h.Db(async db => {
            (await db.InvestorProfiles.FindAsync(investor.InvestorId))!.ReceivePitches = false;
            return await db.SaveChangesAsync();
        });
        var sent = await h.Run<IConnectionRequestFacade, Result<int>>(f => f.SendPitchAsync(owner,
            new(investor.InvestorId!.Value, "We are building an integrated network of freight carriers in Bangladesh.", Guid.NewGuid().ToString())));
        Assert.Equal(ErrorCodes.PitchDisabled, sent.Error.Code);
        Assert.Equal(before, await h.Db(db => db.TokenLedger.CountAsync()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InactiveStartupCannotShareEvenPreviouslyGrantedDocuments(bool deleted)
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var receiver = await h.Investor();
        Task<T> Run<T>(Func<IDocumentFacade, Task<T>> call) => h.Run(call);
        var id = (await Run(f => f.RegisterUploadAsync(owner, "private.pdf", DocumentKind.Legal, 80, "fixture"))).Value;
        await h.Db(async db => { (await db.PrivateDocuments.FindAsync(id))!.ScanStatus = ScanStatus.Clean; return await db.SaveChangesAsync(); });
        Assert.True((await Run(f => f.GrantAsync(owner, id, receiver.InvestorId!.Value))).IsSuccess);
        Assert.Contains(await Run(f => f.ListSharedWithMeAsync(receiver)), row => row.Id == id);
        Assert.True((await Run(f => f.AcceptNdaAsync(receiver, id, NdaAgreement.Version, default))).IsSuccess);
        Assert.True((await Run(f => f.AuthorizeDownloadAsync(receiver, id))).IsSuccess);
        await h.Db(async db => {
            var startup = (await db.Startups.FindAsync(owner.StartupId))!;
            startup.IsDeleted = deleted;
            startup.IsSuspended = !deleted;
            return await db.SaveChangesAsync();
        });
        Assert.DoesNotContain(await Run(f => f.ListSharedWithMeAsync(receiver)), row => row.Id == id);
        Assert.True((await Run(f => f.AcceptNdaAsync(receiver, id, NdaAgreement.Version, default))).IsFailure);
        Assert.True((await Run(f => f.AuthorizeDownloadAsync(receiver, id))).IsFailure);
    }

    [Fact]
    public async Task MessageReportsNeedMembershipAndInspectionEndsWithResolution()
    {
        await using var h = await TestHost.CreateAsync();
        var outsider = await h.Imran();
        var participant = await h.Investor();
        var mod = await h.Admin("moderator");
        var msg = await h.Db(db => db.Messages.FirstAsync(m => m.AuthorName == "Rafi Ahmed"));
        Task<T> Run<T>(Func<IModerationFacade,Task<T>> call) => h.Run(call);
        Task<Result<int>> Report(Actor actor) => Run(f => f.ReportAsync(actor, ReportKind.GroupMessage, $"message:{msg.Id}",
            "Review this message", msg.ConversationId, msg.Id));
        Assert.True((await Report(outsider)).IsFailure);
        var report = await Report(participant);
        Assert.True(report.IsSuccess);
        Assert.True((await Run(f => f.ResolveAsync(mod, report.Value, false, "No policy violation"))).IsSuccess);
        Assert.True((await Run(f => f.InspectReportedMessageAsync(mod, report.Value, "Check again"))).IsFailure);
        Assert.True((await Run(f => f.ResolveAsync(mod, report.Value, true, "Changed decision"))).IsFailure);
    }

    [Fact]
    public async Task DeletedTeamEvidenceIsErasedWithItsReviewDetails()
    {
        await using var h = await TestHost.CreateAsync();
        var member = await h.Team();
        var id = await h.Db(async db => {
            (await db.TeamAccounts.FindAsync(member.TeamAccountId))!.Status = TeamAccountStatus.Deleted;
            var evidence = new ProfileEvidence { TeamAccountId = member.TeamAccountId, Label = "Passport",
                ReferenceUrl = "https://example.test/private", RegistrySource = "Sensitive source", ApprovedLegalName = "Private name" };
            db.Add(evidence);
            await db.SaveChangesAsync();
            return evidence.Id;
        });
        var admin = await h.Admin("verify");
        var queue = await h.Run<IProfileEvidenceFacade, IReadOnlyList<ProfileEvidence>>(v => v.ListAsync(admin, default));
        Assert.DoesNotContain(queue, e => e.Id == id);
        await h.Run<IVerificationFacade,int>(async v => {await v.ProcessEvidenceErasureAsync(); return 0;});
        var row = await h.Db(db => db.Set<ProfileEvidence>().SingleAsync(e => e.Id == id));
        Assert.Null(row.ReferenceUrl);
        Assert.Null(row.RegistrySource);
        Assert.Null(row.ApprovedLegalName);
    }

    [Fact]
    public async Task StartupDirectoryMatchesCityAndTreatsLocationWildcardsLiterally()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder();
        await h.Db(async db => {
            (await db.Startups.FindAsync(founder.StartupId!.Value))!.Location = "Dhaka, Bangladesh";
            return await db.SaveChangesAsync();
        });
        Task<PagedResult<StartupCardDto>> Search(string location) =>
            h.Run<IStartupFacade, PagedResult<StartupCardDto>>(f =>
                f.SearchAsync(Actor.Anonymous, new("Nodi Freight", null, null, location)));

        Assert.Single((await Search(" Dhaka ")).Items);
        Assert.Single((await Search("  ")).Items);
        Assert.Empty((await Search("Chattogram")).Items);
        Assert.Empty((await Search("%")).Items);
        Assert.Empty((await Search("Dh_ka")).Items);
    }

    [Fact]
    public async Task ExpiryIsImmediateAndOwnerActivityDoesNotAddViews()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var id = owner.StartupId!.Value;
        await h.Db(async db => {
            (await db.Startups.FindAsync(id))!.VerifiedUntilUtc = h.Clock.UtcNow;
            return await db.SaveChangesAsync();
        });
        var result = await h.Run<IStartupFacade, PagedResult<StartupCardDto>>(f => f.SearchAsync(Actor.Anonymous, new("Nodi Freight", null, null, null)));
        var card = Assert.Single(result.Items);
        Assert.Equal(VerificationStatus.Expired, card.Status);
        await h.Run<IStartupFacade, Result<StartupDetailDto>>(f => f.GetDetailAsync(owner, id, owner.ViewerKey));
        Assert.Equal(card.Views, await h.Db(db => db.Startups.Where(s => s.Id == id).Select(s => s.ViewCount).SingleAsync()));
    }

    [Fact]
    public async Task FinanceCanFindOlderOrdersAndInvalidEntriesCannotChangeBalances()
    {
        await using var h = await TestHost.CreateAsync();
        var finance = await h.Admin("finance");
        var founder = await h.Founder();
        var id = founder.StartupId!.Value;
        await h.Db(async db => {
            for (int i = 0; i < 105; i++) db.PaymentOrders.Add(new PaymentOrder {
                OrderNumber = $"History-{i}", StartupId = id, PackageId = 1, Status = i == 104 ? PaymentStatus.RequiresReview : PaymentStatus.Pending });
            return await db.SaveChangesAsync();
        });
        var match = await h.Run<IPaymentFacade,IReadOnlyList<OrderDto>>(f => f.ListOrdersAsync(finance, "history-0", PaymentStatus.Pending));
        Assert.Equal("History-0", Assert.Single(match).OrderNumber);
        Assert.Equal(await h.Db(db => db.PaymentOrders.CountAsync(o => o.Status == PaymentStatus.RequiresReview)),
            await h.Run<IPaymentFacade,int>(f => f.CountReviewOrdersAsync(finance, default)));
        var before = await h.Db(db => db.TokenLedger.CountAsync());
        foreach (var (bucket, amount, reason) in new[] { ((TokenBucket)0, 1, "Adjustment"), (TokenBucket.Purchased, int.MaxValue, "Adjustment"), (TokenBucket.Welcome, 2, new string('x',181)) })
            Assert.True((await h.Run<IWalletFacade,Result>(f => f.AdjustAsync(finance, id, bucket, amount, reason, Guid.NewGuid()))).IsFailure);
        Assert.Equal(before, await h.Db(db => db.TokenLedger.CountAsync()));
    }
}

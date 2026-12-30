using RiseUp.Entities.Connections;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RiseUp.AI;
using RiseUp.DataAccess;
using RiseUp.DataAccess.Services;
using RiseUp.Entities.Common;
using RiseUp.Entities.Payments;
using RiseUp.Facade;
using RiseUp.Facade.Common;
using RiseUp.Facade.ConnectionRequests;
using RiseUp.Facade.ConfidentialDocuments;
using RiseUp.Facade.Identity;
using RiseUp.Facade.Investments;
using RiseUp.Facade.Investors;
using RiseUp.Facade.Payments;
using RiseUp.Facade.Notifications;
using RiseUp.Facade.Pitching;
using RiseUp.Facade.Posts;
using RiseUp.Facade.Promotions;
using RiseUp.Facade.TeamAccounts;
using RiseUp.Facade.Startups;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RISEUP_TEST_SQLSERVER")))
            Skip = "Requires a disposable SQL Server (configured in CI).";
    }
}

public class SqlServerCommerceTests
{
    [SqlServerFact]
    public async Task MigratedSqlServerRegistersCreditsAndSpendsExactlyOnce()
    {
        var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("RISEUP_TEST_SQLSERVER"))
        {
            InitialCatalog = "RiseUpTest_" + Guid.NewGuid().ToString("N")
        };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:RiseUp"] = connection.ConnectionString, ["Payments:Gateway"] = "Sandbox",
            ["Payments:WebhookSecret"] = "test-secret"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataAccess(config, false);
        services.AddAi(config);
        services.AddSingleton<RiseUp.Entities.Abstractions.IBusinessFieldProtection>(new RiseUp.Web.UI.Infrastructure.BusinessFieldProtection(
            new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider()));
        services.AddFacade();
        services.AddSingleton(new FundingOptions(true, 500000));
        services.AddSingleton<IFundingProtector>(new RiseUp.Web.UI.Infrastructure.FundingProtector(
            new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider()));
        await using var provider = services.BuildServiceProvider();
        using var setup = provider.CreateScope();
        var db = setup.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        await db.Database.MigrateAsync();
        try
        {
            async Task<T> Run<F, T>(Func<F, Task<T>> act) where F : notnull
            {
                using var scope = provider.CreateScope();
                return await act(scope.ServiceProvider.GetRequiredService<F>());
            }
            async Task<int> Register(PrimaryRole role, string email)
            {
                var result = await Run<IAccountFacade, Result<RegisteredAccount>>(f => f.RegisterAsync(new(role, "Test User",
                    email, role == PrimaryRole.Founder ? "01712345678" : "01712345679", "TestPassword123", true, "Test Startup", null)));
                Assert.True(result.IsSuccess, result.Error.Message);
                Assert.True((await Run<IAccountFacade, Result>(f => f.VerifyEmailAsync(result.Value!.EmailVerificationToken))).IsSuccess);
                Assert.True(await db.MemberProfiles.AnyAsync(p => p.AccountId == result.Value!.AccountId));
                return result.Value!.AccountId;
            }
            var owner = await Register(PrimaryRole.Founder, "founder@integration.example");
            await Register(PrimaryRole.Investor, "investor@integration.example");
            var startup = await db.Startups.SingleAsync();
            var investor = await db.InvestorProfiles.SingleAsync();
            startup.PublicationStatus = PublicationStatus.Published;
            investor.AffiliationVerified = true;
            startup.VerificationStatus = investor.VerificationStatus = VerificationStatus.Verified;
            startup.VerifiedUntilUtc = investor.VerifiedUntilUtc = DateTime.UtcNow.AddDays(30);
            db.TokenPackages.Add(new TokenPackage { Tokens = 10, PriceBdt = 500 });
            await db.SaveChangesAsync();
            var actor = new Actor(owner, "Test User", PrimaryRole.Founder, StartupId: startup.Id);
            var recipient = new Actor(investor.AccountId, investor.DisplayName, PrimaryRole.Investor, InvestorId: investor.Id);
            async Task EnablePitches()
            {
                var preferences = await Run<IInvestorFacade, Result>(f => f.UpdatePreferencesAsync(recipient,
                    new("Investing in early startups", "", [], null, null, "Angel", AnyIndustry: true,
                        AnyStage: true, AcceptNoFeePledge: true), default));
                Assert.True(preferences.IsSuccess, preferences.Error.Message);
                var enabled = await Run<IInvestorFacade, Result>(f => f.SetReceivePitchesAsync(recipient, true));
                Assert.True(enabled.IsSuccess, enabled.Error.Message);
            }
            Task<Result<RegisteredAccount>> RegisterInvestor(string email, string phone) =>
                Run<IAccountFacade, Result<RegisteredAccount>>(f => f.RegisterAsync(
                    new(PrimaryRole.Investor, "Concurrent Investor", email, phone, "TestPassword123", true)));
            var duplicate = await RegisterInvestor("duplicate@integration.example", "+880 1712-345678");
            Assert.Equal(ErrorCodes.PhoneTaken, duplicate.Error.Code);
            var attempts = await Task.WhenAll(
                RegisterInvestor("first@integration.example", "01612345678"),
                RegisterInvestor("second@integration.example", "008801612345678"));
            Assert.Single(attempts, result => result.IsSuccess);
            Assert.Single(attempts, result => result.IsFailure);
            var order = await Run<IPaymentFacade, Result<CheckoutDto>>(f => f.CreateOrderAsync(actor, 1));
            Assert.True(order.IsSuccess, order.Error.Message);
            var payload = $"{order.Value!.OrderNumber}|test-bank-1|PAID";
            Task<Result> Confirm() => Run<IPaymentFacade, Result>(f => f.HandleWebhookAsync(payload, SandboxPaymentGateway.Sign(payload, "test-secret")));
            var callbacks = await Task.WhenAll(Confirm(), Confirm());
            Assert.Contains(callbacks, r => r.IsSuccess);
            Assert.True((await Confirm()).IsFailure);
            var request = new SendPitchRequest(investor.Id, "We make crop storage equipment for growers and would like to discuss a seed investment.", "one-pitch");
            var incompletePreferences = await Run<IConnectionRequestFacade, Result<int>>(f => f.SendPitchAsync(actor, request));
            Assert.Equal(ErrorCodes.PitchDisabled, incompletePreferences.Error.Code);
            Assert.Equal(10, (await db.Wallets.AsNoTracking().SingleAsync()).PurchasedBalance);
            await EnablePitches();
            Task<Result<int>> Send() => Run<IConnectionRequestFacade, Result<int>>(f => f.SendPitchAsync(actor, request));
            var pitchAttempts = await Task.WhenAll(Send(), Send());
            Assert.Single(pitchAttempts, attempt => attempt.IsSuccess);
            var restrictions = await Run<IConnectionRequestFacade, IReadOnlyDictionary<int, string>>(
                f => f.PitchRestrictionsAsync(actor, [investor.Id], CancellationToken.None));
            Assert.Contains("Request pending", restrictions[investor.Id]);
            Assert.True((await Run<IConnectionRequestFacade, Result<int>>(f => f.SendPitchAsync(actor, request))).IsFailure);
            Assert.Equal(9, (await db.Wallets.AsNoTracking().SingleAsync()).PurchasedBalance);
            Assert.Equal(2, await db.TokenLedger.CountAsync());

            // Upgrade a legacy pitch, then race two replies to the imported item.
            var sent = await db.ConnectionRequests.SingleAsync();
            sent.InfoRequestMessage = "Quarterly revenue";
            sent.InfoRequestedAtUtc = sent.SentAtUtc;
            await db.SaveChangesAsync();
            // Build the legacy fixture in this disposable database before exercising its upgrade.
            await db.Database.MigrateAsync("20261121060046_MemberProfileLogo");
            // Upgrade a populated installation. Duplicates must be reported without altering either account.
            await db.UserAccounts.Where(u => u.Id == investor.AccountId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Phone, "+880 1712-345678"));
            var collision = await Assert.ThrowsAsync<SqlException>(() => db.Database.MigrateAsync());
            Assert.Equal(51002, collision.Number);
            Assert.Equal(3, await db.UserAccounts.CountAsync());
            await db.UserAccounts.Where(u => u.Id == investor.AccountId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Phone, "01712345679"));
            await db.Database.MigrateAsync("20261124160453_UniqueAccountContacts");
            await db.Database.ExecuteSqlRawAsync("UPDATE Startups SET FundingGoalUsd = 12345.67");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE InvestorProfiles SET TicketMinUsd = 100, TicketMaxUsd = 15000 WHERE Id = {investor.Id}");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO TeamAccounts (StartupId, Username, Email, FullName, Designation, PasswordHash,
                    Status, PreviousConversationIds, CreatedAtUtc)
                VALUES ({startup.Id}, 'legacy.member', 'legacy@integration.example', 'Legacy Member', 'Analyst',
                    'test-hash', 2, '17,24', SYSUTCDATETIME())
                """);
            await db.Database.MigrateAsync();
            // Upgrading an existing account must not fabricate consent to the new pledge.
            Assert.Null(await db.InvestorProfiles.Where(i => i.Id == investor.Id).Select(i => i.NoFeePledgeAcceptedAtUtc).SingleAsync());
            Assert.Equal(1_481_480.40m, await db.Startups.Select(s => s.FundingGoalBdt).SingleAsync());
            Assert.Equal(1_800_000m, await db.InvestorProfiles.Where(i => i.Id == investor.Id).Select(i => i.TicketMaxBdt).SingleAsync());
            Assert.Equal(500m, await db.TokenPackages.Select(p => p.PriceBdt).SingleAsync());
            // Downgrading removes affiliation review data. Explicitly restore this fixture's approval.
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE InvestorProfiles SET AffiliationVerified = 1 WHERE Id = {investor.Id}");
            await EnablePitches();
            var legacyMember = await db.TeamAccounts.AsNoTracking().SingleAsync();
            Assert.Equal(TeamGroupMode.Selected, legacyMember.GroupMode);
            Assert.Equal("17,24", legacyMember.PreviousConversationIds);
            var teamMember = await Run<ITeamAccountFacade, Result<OneTimeCredential>>(f => f.CreateAsync(actor,
                new("Team Analyst", "Analyst", "team.analyst", "Analyst@integration.example", null, "AnalystPass123")));
            Assert.True(teamMember.IsSuccess, teamMember.Error.Message);
            // The same SQL Server flow shown in the investor UI: owner selects, member consents, investor opens.
            var teamActor = new Actor(null, "Team Analyst", PrimaryRole.TeamMember, StartupId: startup.Id, TeamAccountId: teamMember.Value!.TeamAccountId);
            Assert.True((await Run<ITeamAccountFacade, Result>(f => f.SetVisibilityAsync(actor, teamActor.TeamAccountId.Value, true))).IsSuccess);
            Assert.True((await Run<ITeamAccountFacade, Result>(f => f.ApproveListingAsync(teamActor, true, default))).IsSuccess);
            var teamListing = await Run<IStartupFacade, Result<StartupDetailDto>>(f => f.GetDetailAsync(recipient, startup.Id, recipient.ViewerKey));
            Assert.Contains(teamListing.Value!.Team!, t => t.TeamAccountId == teamActor.TeamAccountId);
            Assert.True((await Run<RiseUp.Facade.Profiles.IProfileFacade, Result<RiseUp.Facade.Profiles.TeamMemberProfileDto>>(f => f.GetTeamMemberAsync(recipient, teamActor.TeamAccountId.Value))).IsSuccess);

            var login = await Run<IAccountFacade, Result<SignedInUser>>(f => f.SignInAsync(" ANALYST@INTEGRATION.EXAMPLE ", "AnalystPass123"));
            Assert.True(login.IsSuccess, login.Error.Message);
            Assert.Equal(teamMember.Value!.TeamAccountId, login.Value!.TeamAccountId);
            var item = await db.PitchInfoItems.AsNoTracking().SingleAsync();
            Assert.Equal(sent.InfoRequestMessage, item.Prompt);
            Assert.Equal(sent.InfoRequestedAtUtc, item.CreatedAtUtc);
            Task<Result> Reply(string text) => Run<IPitchRoomFacade, Result>(f => f.ReplyToInfoAsync(actor, sent.Id, item.Id, text, null));
            var replies = await Task.WhenAll(Reply("First response"), Reply("Second response"));
            Assert.Single(replies, r => r.IsSuccess);
            Assert.Single(replies, r => r.Error.Code == ErrorCodes.Conflict);
            Assert.Equal(1, await db.Notifications.CountAsync(n => n.Text.Contains("replied to your information request")));
            var room = await Run<IPitchRoomFacade, Result<PitchRoomDto>>(f => f.GetAsync(recipient, sent.Id));
            Assert.True(room.IsSuccess, room.Error.Message);
            Assert.Null(room.Value!.Package);
            Assert.Equal(request.Text, room.Value.Note);
            Assert.True(room.Value.CanDecide);
            var profile = await Run<IStartupFacade, Result<StartupDetailDto>>(f => f.GetDetailAsync(recipient, startup.Id, recipient.ViewerKey));
            Assert.Equal(sent.Id, profile.Value!.PendingPitchRequestId);
            Assert.False(profile.Value.ViewerCanInvite);
            var moreInfo = await Run<IPitchRoomFacade, Result>(f => f.RequestMoreInfoAsync(recipient, sent.Id, "Retention by cohort\nNext hires"));
            Assert.True(moreInfo.IsSuccess, moreInfo.Error.Message);
            Assert.Equal(3, await db.PitchInfoItems.CountAsync(i => i.RequestId == sent.Id));
            var signals = await Run<INotificationFacade, RiseUp.Entities.Governance.InboxState>(f => f.GetInboxAsync(recipient));
            Assert.True(signals.LatestAlertId > 0);
            Assert.Equal(0, signals.LatestMessageId);

            var decline = await Run<IConnectionRequestFacade, Result>(f => f.RespondAsync(recipient, sent.Id, false, null));
            Assert.True(decline.IsSuccess, decline.Error.Message);
            var invite = await Run<IConnectionRequestFacade, Result<int>>(f => f.SendInvitationAsync(recipient, startup.Id, "Let's connect.", "invite-after-pitch"));
            Assert.True(invite.IsSuccess, invite.Error.Message);
            var invited = await Run<IStartupFacade, Result<StartupDetailDto>>(f => f.GetDetailAsync(recipient, startup.Id, recipient.ViewerKey));
            Assert.True(invited.Value!.InvitationPending);
            Assert.False(invited.Value.ViewerCanInvite);
            var accepted = await Run<IConnectionRequestFacade, Result>(f => f.RespondAsync(actor, invite.Value, true, null));
            Assert.True(accepted.IsSuccess, accepted.Error.Message);
            var chatId = await db.Conversations.Select(c => c.Id).SingleAsync();
            var start = DateTime.UtcNow.AddDays(2).Date;
            var meeting = await Run<IMeetingFacade, Result<int>>(f => f.ProposeAsync(recipient, chatId, [start], "Discuss milestones"));
            Assert.True(meeting.IsSuccess, meeting.Error.Message);
            var acceptedSlot = await Run<IMeetingFacade, Result>(f => f.AcceptAsync(actor, meeting.Value, start, chatId, default));
            Assert.True(acceptedSlot.IsSuccess, acceptedSlot.Error.Message);
            Assert.Equal(start, await db.Meetings.Select(m => m.ConfirmedSlotUtc).SingleAsync());
            var cancelled = await Run<IMeetingFacade, Result>(f => f.CancelAsync(recipient, meeting.Value, chatId, default));
            Assert.True(cancelled.IsSuccess, cancelled.Error.Message);
            Assert.Equal(MeetingStatus.Cancelled, await db.Meetings.Select(m => m.Status).SingleAsync());

            // Separate contexts compete for the last deck slot and retry the same grant.
            Task<Result<int>> AddDeck() => Run<IDocumentFacade, Result<int>>(f => f.RegisterUploadAsync(
                actor, new string('a', 196) + ".pdf", DocumentKind.PitchDeck, 100, Guid.NewGuid().ToString("N")));
            var uploads = await Task.WhenAll(AddDeck(), AddDeck());
            var documentId = Assert.Single(uploads, result => result.IsSuccess).Value;
            Assert.Equal(ErrorCodes.Conflict, Assert.Single(uploads, result => result.IsFailure).Error.Code);
            var deck = await db.PrivateDocuments.SingleAsync();
            deck.ScanStatus = ScanStatus.Clean;
            await db.SaveChangesAsync();
            Task<Result> ShareDeck() => Run<IDocumentFacade, Result>(f => f.GrantAsync(actor, documentId, investor.Id));
            Assert.All(await Task.WhenAll(ShareDeck(), ShareDeck()), r => Assert.True(r.IsSuccess, r.Error.Message));
            Assert.Equal(1, await db.DocumentAccessGrants.CountAsync());
            Assert.Equal(1, await db.Notifications.CountAsync(n => n.Link == $"/library#document-{documentId}"));
            Assert.True((await Run<IDocumentFacade, Result>(f => f.RevokeAsync(actor, documentId, investor.Id))).IsSuccess);
            Assert.Empty(await Run<IDocumentFacade, IReadOnlyList<DocumentDto>>(f => f.ListSharedWithMeAsync(recipient)));

            db.PromotionPackages.Add(new PromotionPackage { Days = 1, CostPurchasedTokens = 3 });
            await db.SaveChangesAsync();
            var update = new SubmitPostRequest(null, PostCategory.Products, "Our launch", "The new order tracker is available today.");
            var draft = await Run<IPostFacade, Result<int>>(f => f.SaveDraftAsync(actor, update));
            Assert.True(draft.IsSuccess, draft.Error.Message);
            var post = await Run<IPostFacade, Result<int>>(f => f.SubmitAsync(actor, update with { PostId = draft.Value }));
            Assert.True(post.IsSuccess, post.Error.Message);
            var requestId = Guid.NewGuid();
            var balance = await db.Wallets.Select(w => w.PurchasedBalance).SingleAsync();
            Task<Result<int>> Promote() => Run<IPromotionFacade, Result<int>>(f => f.PurchaseAsync(actor, post.Value, 1, 3, requestId, default));
            var purchases = await Task.WhenAll(Promote(), Promote());
            Assert.Single(purchases, r => r.IsSuccess);
            Assert.Single(purchases, r => r.Error.Code == ErrorCodes.Conflict);
            Assert.Equal(balance - 3, await db.Wallets.Select(w => w.PurchasedBalance).SingleAsync());
            Assert.Equal(1, await db.TokenLedger.CountAsync(l => l.Reference == $"post:{post.Value}"));
            var feed = await Run<IPostFacade, IReadOnlyList<FeedItemDto>>(f => f.GetFeedAsync(Actor.Anonymous, "for-you", null, 10));
            Assert.Contains(feed, item => item.Id == post.Value && item.IsPromoted);
            Assert.Equal(1, await db.Promotions.Where(c => c.PostId == post.Value).Select(c => c.Impressions).SingleAsync());

            var terms = new FundingTerms(1200000m, "SQL-01", DateOnly.FromDateTime(DateTime.UtcNow),
                "Test agreement", Guid.NewGuid(), true, "Equity", "Seed");
            var proposed = await Run<IFundingFacade, Result<int>>(f => f.StartAsync(recipient, startup.Id, investor.Id, terms, default));
            Assert.True(proposed.IsSuccess, proposed.Error.Message);
            var fundingHome = (await Run<IFundingFacade, Result<FundingDashboard>>(f => f.DashboardAsync(actor, default))).Value!;
            Assert.Contains(fundingHome.Rows, row => row.Case.Id == proposed.Value && row.MyTurn);
            Assert.Contains(fundingHome.History, e => e.CaseId == proposed.Value && e.Action == "Terms proposed");
            var fundingRoom = (await Run<IFundingFacade, Result<FundingRoom>>(f => f.GetAsync(actor, proposed.Value, default))).Value!;
            Assert.False(fundingRoom.PaymentAllowed);
            Assert.Equal("Seed", fundingRoom.Case.Contract!.Round);
            Assert.True((await Run<IFundingFacade, Result>(f => f.ActAsync(actor, proposed.Value,
                new FundingAction(fundingRoom.Case.Version, "cancel"), null, default))).IsSuccess);
            Assert.Empty(await Run<IInvestmentFacade, IReadOnlyList<PublishedInvestment>>(f => f.ForInvestorAsync(investor.Id, default)));

            var investment = await Run<IInvestmentFacade, Result>(f => f.ProposeAsync(recipient, startup.Id, investor.Id, 0,
                1200000.75m, DateOnly.FromDateTime(DateTime.UtcNow), null, default));
            Assert.True(investment.IsSuccess, investment.Error.Message);
            var revisionId = await db.InvestmentRevisions.Select(r => r.Id).SingleAsync();
            var confirmed = await Run<IInvestmentFacade, Result>(f => f.DecideAsync(actor, startup.Id, investor.Id, revisionId, true, false, default));
            Assert.True(confirmed.IsSuccess, confirmed.Error.Message);
            Assert.Empty(await Run<IInvestmentFacade, IReadOnlyList<PublishedInvestment>>(f => f.ForStartupAsync(startup.Id, default)));
            var companyConsent = await Run<IInvestmentFacade, Result>(f => f.PublicationConsentAsync(actor, startup.Id, investor.Id, revisionId, true, true, default));
            Assert.True(companyConsent.IsSuccess, companyConsent.Error.Message);
            Assert.Empty(await Run<IInvestmentFacade, IReadOnlyList<PublishedInvestment>>(f => f.ForStartupAsync(startup.Id, default)));
            var listingConsent = await Run<IInvestmentFacade, Result>(f => f.PublicationConsentAsync(recipient, startup.Id, investor.Id, revisionId, true, false, default));
            Assert.True(listingConsent.IsSuccess, listingConsent.Error.Message);
            Assert.Null(Assert.Single(await Run<IInvestmentFacade, IReadOnlyList<PublishedInvestment>>(f => f.ForStartupAsync(startup.Id, default))).AmountBdt);
            var amountConsent = await Run<IInvestmentFacade, Result>(f => f.PublicationConsentAsync(recipient, startup.Id, investor.Id, revisionId, true, true, default));
            Assert.True(amountConsent.IsSuccess, amountConsent.Error.Message);
            var backer = Assert.Single(await Run<IInvestmentFacade, IReadOnlyList<PublishedInvestment>>(f => f.ForStartupAsync(startup.Id, default)));
            Assert.Equal(1200000.75m, backer.AmountBdt);
            var portfolio = await Run<IInvestmentFacade, IReadOnlyList<PublishedInvestment>>(f => f.ForInvestorAsync(investor.Id, default));
            Assert.Equal(backer, Assert.Single(portfolio));

            // Exercise first-admin provisioning and durable MFA on the deployed database engine.
            var key = System.Text.Encoding.ASCII.GetBytes("12345678901234567890");
            var counter = new byte[8];
            System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(counter, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
#pragma warning disable CA5350 // Authenticator-compatible TOTP test fixture.
            var digest = System.Security.Cryptography.HMACSHA1.HashData(key, counter);
#pragma warning restore CA5350
            var offset = digest[^1] & 15;
            var value = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(digest.AsSpan(offset, 4)) & int.MaxValue;
            var code = (value % 1_000_000).ToString("D6");
            var provision = await Run<AdminBootstrapper, Result>(f => f.CreateAsync("Test Operator", "operator@integration.example",
                "OperatorPass123", Convert.ToBase64String(key), code));
            Assert.True(provision.IsSuccess, provision.Error.Message);
            var adminLogin = (await Run<IAccountFacade, Result<SignedInUser>>(f => f.SignInAsync("operator@integration.example", "OperatorPass123"))).Value!;
            Assert.True(adminLogin.MfaRequired);
            Assert.True((await Run<IAccountFacade, Result>(f => f.VerifyMfaAsync(adminLogin.AccountId!.Value, adminLogin.MfaChallenge!, code))).IsSuccess);
            Assert.True((await Run<IAccountFacade, Result>(f => f.VerifyMfaAsync(adminLogin.AccountId!.Value, adminLogin.MfaChallenge!, code))).IsFailure);
            var nextLogin = (await Run<IAccountFacade, Result<SignedInUser>>(f => f.SignInAsync("operator@integration.example", "OperatorPass123"))).Value!;
            Assert.True((await Run<IAccountFacade, Result>(f => f.VerifyMfaAsync(nextLogin.AccountId!.Value, nextLogin.MfaChallenge!, code))).IsFailure);
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}

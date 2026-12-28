using Microsoft.Extensions.Configuration;
using RiseUp.Facade.Verification;
using RiseUp.Web.UI.Jobs;
using RiseUp.Facade.Discovery;
using RiseUp.Facade.Notifications;
using RiseUp.Facade.Moderation;
using RiseUp.Facade.ConfidentialDocuments;
using Microsoft.Extensions.DependencyInjection;
using RiseUp.Entities.Abstractions;
using RiseUp.Facade.Payments;
using RiseUp.Facade.Identity;
using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Facade.ConnectionRequests;
using RiseUp.Facade.Investors;
using RiseUp.Facade.Pitching;
using RiseUp.Facade.Posts;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

// Functional audit regressions. No external providers or persistent databases are used.
public class FunctionalReviewTests
{
    private sealed class OfflineGateway : IHostedPaymentGateway
    {
        public string Name => "Offline test";
        public PaymentMode Mode => PaymentMode.HostedTest;
        public Task<CheckoutSession> CreateCheckoutAsync(string orderNumber, decimal amountBdt, CheckoutCustomer customer, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<ProviderPayment> CheckAsync(string orderNumber, string? validationId, CancellationToken ct)
            => throw new HttpRequestException("Simulated connection failure");
    }

    [Fact]
    public async Task ProviderRetriesAllowNextWaitingOrderToProgress()
    {
        await using var h = await TestHost.CreateAsync(configure: s => s.AddSingleton<IPaymentGateway>(new OfflineGateway()));
        var founder = await h.Founder();
        await h.Db(async db =>
        {
            var pack = await db.TokenPackages.FirstAsync();
            for (var i = 1; i <= 21; i++) db.PaymentOrders.Add(new() { StartupId = founder.StartupId!.Value, PackageId = pack.Id, OrderNumber = $"RT-{i:000}", Status = PaymentStatus.Pending, TokensSnapshot = pack.Tokens, PriceBdtSnapshot = pack.PriceBdt });
            return await db.SaveChangesAsync();
        });
        h.Clock.Advance(TimeSpan.FromDays(2));
        Task<IReadOnlyList<string>> Due() => h.Run<IPaymentFacade, IReadOnlyList<string>>(p => p.DueForReconciliationAsync());
        var first = await Due();
        Assert.Equal(20, first.Count);
        foreach (var n in first)
        {
            var result = await h.Run<IPaymentFacade, Result>(p => p.ConfirmHostedAsync(n, null));
            Assert.Equal(ErrorCodes.PaymentUnavailable, result.Error.Code);
        }
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.NotEmpty((await Due()).Except(first));
    }

    [Fact]
    public async Task OpenReportStaysInModeratorQueueAfterNewerResolvedCases()
    {
        await using var h = await TestHost.CreateAsync();
        var mod = await h.Admin("moderator");
        var author = await h.Investor();
        var first = await h.Run<IModerationFacade, Result<int>>(m => m.ReportAsync(author, ReportKind.Post, "post:1", "Please review this post"));
        Assert.True(first.IsSuccess);
        h.Clock.Advance(TimeSpan.FromMinutes(2));
        await h.Db(async db =>
        {
            for (var i = 0; i < 200; i++) db.Reports.Add(new() { ReporterAccountId = author.AccountId!.Value, Kind = ReportKind.Post, TargetReference = $"post:{i + 2}", Reason = "Sample", Status = ReportStatus.Dismissed, ResolutionNote = "Done" });
            return await db.SaveChangesAsync();
        });
        var list = await h.Run<IModerationFacade, IReadOnlyList<ReportDto>>(m => m.ListReportsAsync(mod));
        Assert.Contains(list, r => r.Id == first.Value && r.Status == ReportStatus.Open);
        var expected = await h.Db(db => db.Reports.CountAsync(r => r.Status == ReportStatus.Open));
        Assert.Equal(expected, await h.Run<IModerationFacade, int>(m => m.CountOpenReportsAsync(mod, default)));
    }

    [Fact]
    public async Task MissingFilesDoNotStallScanningOfAvailableDocuments()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder();
        var upload = await h.UploadAsync("%PDF-1.4\n%%EOF"u8.ToArray(), "available.pdf", "application/pdf");
        await h.Db(async db =>
        {
            for (var i = 0; i < 50; i++) db.PrivateDocuments.Add(new() { StartupId = founder.StartupId!.Value, Kind = DocumentKind.Supporting, FileName = $"missing-{i}.pdf", SizeBytes = 20, StorageKey = Guid.NewGuid().ToString("N"), ScanStatus = ScanStatus.Pending });
            await db.SaveChangesAsync();
            db.PrivateDocuments.Add(new() { StartupId = founder.StartupId!.Value, Kind = DocumentKind.Supporting, FileName = upload.FileName, SizeBytes = upload.SizeBytes, StorageKey = upload.StorageKey, ScanStatus = ScanStatus.Pending });
            return await db.SaveChangesAsync();
        });
        for (var n = 0; n < 3; n++)
        {
            await h.Run<IDocumentFacade, int>(d => d.ProcessScanQueueAsync());
            h.Clock.Advance(TimeSpan.FromMinutes(1));
        }
        Assert.Equal(ScanStatus.Clean, await h.Db(db => db.PrivateDocuments.Where(d => d.StorageKey == upload.StorageKey).Select(d => d.ScanStatus).SingleAsync()));
    }

    [Fact]
    public async Task QuestionClosesWhenPitchExpires()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.SignIn("hello@takaledger.example");
        var investor = await h.Investor();
        var pitch = await h.Db(db => db.ConnectionRequests.SingleAsync(p => p.IdempotencyKey == "seed:r4"));
        Assert.True((await h.Run<IPitchRoomFacade, Result>(r => r.AskAsync(investor, pitch.Id, "What changed?"))).IsSuccess);
        var q = await h.Db(db => db.PitchQuestions.SingleAsync(x => x.RequestId == pitch.Id && x.Text == "What changed?"));
        h.Clock.UtcNow = pitch.ExpiresAtUtc;
        await h.Run<IConnectionRequestFacade, int>(r => r.ExpireDueAsync());
        Assert.Equal(RequestStatus.Expired, await h.Db(db => db.ConnectionRequests.Where(p => p.Id == pitch.Id).Select(p => p.Status).SingleAsync()));
        var reply = await h.Run<IPitchRoomFacade, Result>(r => r.AnswerAsync(founder, q.Id, "Late reply"));
        Assert.Equal(ErrorCodes.NotPending, reply.Error.Code);
    }

    [Fact]
    public async Task ExpiredPitchDoesNotBlockResendBetweenJobRuns()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder();
        var investor = await h.Imran();
        Task<Result<int>> Send() => h.Run<IConnectionRequestFacade, Result<int>>(s => s.SendPitchAsync(founder, new(investor.InvestorId!.Value, "Nodi Freight connects SME shippers with vetted carriers across 38 districts.", Guid.NewGuid().ToString("N"))));
        var first = await Send();
        Assert.True(first.IsSuccess, first.Error.Message);
        h.Clock.UtcNow = await h.Db(db => db.ConnectionRequests.Where(p => p.Id == first.Value).Select(p => p.ExpiresAtUtc).SingleAsync());
        var retry = await Send();
        Assert.True(retry.IsSuccess, retry.Error.Message);
    }

    [Fact]
    public async Task RetryingSameFailedPitchKeepsOneDraft()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder();
        var paused = await h.Nusrat();
        Assert.True((await h.Run<IInvestorFacade, Result>(f => f.SetReceivePitchesAsync(paused, false))).IsSuccess);
        var input = new SendPitchRequest(paused.InvestorId!.Value, "Nodi Freight pilot discussion request", Guid.NewGuid().ToString("N"));
        for (var i = 0; i < 2; i++)
        {
            var result = await h.Run<IConnectionRequestFacade, Result<int>>(s => s.SendPitchAsync(founder, input));
            Assert.True(result.IsFailure);
        }
        Assert.Equal(1, await h.Db(db => db.PitchDrafts.CountAsync(d => d.StartupId == founder.StartupId && d.Text == input.Text)));
    }

    [Fact]
    public async Task DraftStartupCannotBeShownAsReadyToPitch()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder();
        var investor = await h.Imran();
        Task<Result<InvestorDetailDto>> Detail() => h.Run<IInvestorFacade, Result<InvestorDetailDto>>(f => f.GetDetailAsync(founder, investor.InvestorId!.Value));
        Assert.True((await Detail()).Value!.ViewerCanPitch, "Fixture must first be eligible");
        await h.Db(async db =>
        {
            var s = await db.Startups.SingleAsync(x => x.Id == founder.StartupId);
            s.PublicationStatus = PublicationStatus.Draft;
            return await db.SaveChangesAsync();
        });
        Assert.False((await Detail()).Value!.ViewerCanPitch);
    }

    [Fact]
    public async Task PermanentStartupClosureReleasesTeamEmailReservation()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder();
        var team = await h.Team();
        var member = await h.Db(db => db.TeamAccounts.SingleAsync(t => t.Id == team.TeamAccountId));
        Assert.Equal(founder.StartupId, member.StartupId);
        var closed = await h.Run<IAccountFacade, Result>(a => a.DeleteAccountAsync(founder, "DELETE"));
        Assert.True(closed.IsSuccess, closed.Error.Message);
        var count = await h.Db(db => db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM AccountContacts WHERE OwnerKind=2 AND OwnerId={member.Id}").SingleAsync());
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task OpeningAlertsDoesNotMarkAnUnlistedAlertRead()
    {
        await using var h = await TestHost.CreateAsync();
        var recipient = await h.Investor();
        var oldest = await h.Db(async db =>
        {
            for (var i = 0; i < 101; i++) db.Notifications.Add(new() { RecipientAccountId = recipient.AccountId, Text = $"Test alert {i}", Link = "/dashboard", CreatedAtUtc = h.Clock.UtcNow.AddMinutes(i - 110) });
            await db.SaveChangesAsync();
            return await db.Notifications.Where(n => n.Text == "Test alert 0").Select(n => n.Id).SingleAsync();
        });
        var visible = await h.Run<INotificationFacade, IReadOnlyList<NotificationDto>>(n => n.ListAsync(recipient));
        Assert.DoesNotContain(visible, n => n.Id == oldest);
        var older = await h.Run<INotificationFacade, IReadOnlyList<NotificationDto>>(n => n.ListAsync(recipient, 2));
        Assert.Contains(older, n => n.Id == oldest);
        await h.Run<INotificationFacade, bool>(async n => { await n.MarkAlertsReadAsync(recipient, visible.Select(x => x.Id).ToArray()); return true; });
        Assert.False(await h.Db(db => db.Notifications.Where(n => n.Id == oldest).Select(n => n.IsRead).SingleAsync()));
    }

    [Fact]
    public async Task ExpiredMeetingIsClosedAndConfirmedMeetingCancellationNotifies()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var investor = await h.Investor();
        var room = await h.Db(db => db.Conversations.SingleAsync(c => c.StartupId == owner.StartupId && c.InvestorId == investor.InvestorId));
        var start = h.Clock.UtcNow.AddDays(1);
        Task<Result<int>> Propose() => h.Run<IMeetingFacade, Result<int>>(x => x.ProposeAsync(owner, room.Id, [start], null));
        var confirmed = await Propose();
        Assert.True((await h.Run<IMeetingFacade, Result>(x => x.AcceptAsync(investor, confirmed.Value, start))).IsSuccess);
        Assert.True((await h.Run<IMeetingFacade, Result>(x => x.CancelAsync(owner, confirmed.Value))).IsSuccess);
        Assert.True(await h.Db(db => db.Notifications.AnyAsync(n => n.RecipientAccountId == investor.AccountId && n.Text.Contains("cancelled the confirmed meeting"))));
        var other = await Propose();
        h.Clock.UtcNow = start;
        var list = await h.Run<IMeetingFacade, IReadOnlyList<MeetingDto>>(x => x.ListAsync(owner, room.Id));
        Assert.Contains(list, m => m.Id == other.Value && m.Expired && !m.CanCancel && !m.CanAccept);
    }

    [Fact]
    public async Task SavedPostRemainsAvailableAfterMorePosts()
    {
        await using var h = await TestHost.CreateAsync();
        var reader = await h.Investor();
        var post = await h.Db(db => db.Posts.FirstAsync(p => p.LiveTitle != null && !p.IsHidden && p.StartupId != null));
        Assert.True((await h.Run<IPostFacade, Result<bool>>(p => p.ToggleSaveAsync(reader, post.Id))).Value);
        Task<IReadOnlyList<FeedItemDto>> Saved() => h.Run<IPostFacade, IReadOnlyList<FeedItemDto>>(p => p.GetFeedAsync(reader, "saved", null, 20));
        Assert.Contains(await Saved(), p => p.Id == post.Id);
        await h.Db(async db =>
        {
            for (var i = 0; i < 201; i++) db.Posts.Add(new() { StartupId = post.StartupId, LiveTitle = $"Update {i}", LiveBody = "New post", Category = post.Category, PublishedAtUtc = h.Clock.UtcNow.AddMinutes(1) });
            return await db.SaveChangesAsync();
        });
        Assert.Contains(await Saved(), p => p.Id == post.Id);
    }

    [Fact]
    public async Task NewCommentCanBeReadOnBusyPost()
    {
        await using var h = await TestHost.CreateAsync();
        var reader = await h.Investor();
        var id = await h.Db(db => db.Posts.Select(p => p.Id).FirstAsync());
        await h.Db(async db =>
        {
            for (var i = 0; i < 500; i++) db.PostComments.Add(new() { PostId = id, Depth = 1, AuthorAccountId = reader.AccountId!.Value, AuthorName = "Tester", Body = $"Comment {i}" });
            return await db.SaveChangesAsync();
        });
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        var added = await h.Run<IPostFacade, Result<int>>(p => p.CommentAsync(reader, id, null, "New comment"));
        Assert.True(added.IsSuccess);
        var detail = await h.Run<IPostFacade, Result<PostDetailDto>>(p => p.GetDetailAsync(reader, id));
        Assert.Contains(detail.Value!.Comments, c => c.Id == added.Value);
        var cursor = detail.Value.Comments.Where(c => c.ParentId == null).Min(c => c.Id);
        var older = await h.Run<IPostFacade, Result<PostDetailDto>>(p => p.GetDetailAsync(reader, id, cursor));
        Assert.NotEmpty(older.Value!.Comments);
        Assert.All(older.Value.Comments.Where(c => c.ParentId == null), c => Assert.True(c.Id < cursor));
    }

    [Fact]
    public async Task RemovingParentKeepsReplyReachableFromThreadRoot()
    {
        await using var h = await TestHost.CreateAsync();
        var a = await h.Investor();
        var b = await h.Imran();
        var id = await h.Db(db => db.Posts.Select(p => p.Id).FirstAsync());
        var parent = await h.Run<IPostFacade, Result<int>>(p => p.CommentAsync(a, id, null, "Parent"));
        Assert.True(parent.IsSuccess);
        var child = await h.Run<IPostFacade, Result<int>>(p => p.CommentAsync(b, id, parent.Value, "Reply"));
        Assert.True(child.IsSuccess);
        Assert.True((await h.Run<IPostFacade, Result>(p => p.DeleteCommentAsync(a, parent.Value))).IsSuccess);
        var detail = await h.Run<IPostFacade, Result<PostDetailDto>>(p => p.GetDetailAsync(b, id));
        var comments = detail.Value!.Comments;
        var removed = comments.Single(c => c.Id == parent.Value);
        Assert.True(removed.Deleted);
        Assert.Empty(removed.Body);
        Assert.Empty(removed.AuthorName);
        Assert.Null(removed.AuthorPhotoUrl);
        var reply = comments.Single(c => c.Id == child.Value);
        Assert.True(reply.ParentId == null || comments.Any(c => c.Id == reply.ParentId), "Reply references a missing parent");
    }

    [Fact]
    public async Task ElapsedPromotionIsNotServedWhileWaitingForClockJob()
    {
        await using var h = await TestHost.CreateAsync();
        var reader = await h.Investor();
        var id = await h.Db(async db =>
        {
            var promo = await db.Promotions.SingleAsync(p => p.Status == PromotionStatus.Active);
            promo.LastTickUtc = h.Clock.UtcNow;
            promo.RemainingSeconds = 5;
            await db.SaveChangesAsync();
            return promo.PostId;
        });
        Task<IReadOnlyList<FeedItemDto>> Feed() => h.Run<IPostFacade, IReadOnlyList<FeedItemDto>>(f => f.GetFeedAsync(reader, "foryou", null, 10));
        Assert.Contains(await Feed(), p => p.Id == id && p.IsPromoted);
        h.Clock.Advance(TimeSpan.FromSeconds(10));
        Assert.DoesNotContain(await Feed(), p => p.Id == id && p.IsPromoted);
    }

    [Fact]
    public void MissingTicketAndGoalDoNotEarnFundingPoints()
    {
        var startup = new MatchProfile(1, [], [], null, 0, "", "");
        var investor = new MatchProfile(2, [], [], 0, 0, "", "");
        Assert.Equal(0, RuleBasedMatcher.Score(startup, investor).Score);
    }

    [Fact]
    public async Task StrongInvestorAfterFirstFiveHundredIsRanked()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var last = await h.Db(async db =>
        {
            var startup = await db.Startups.SingleAsync(s => s.Id == owner.StartupId);
            startup.Tagline = "Multimodal warehouse fulfillment";
            var users = Enumerable.Range(0, 501).Select(i => new RiseUp.Entities.Identity.UserAccount
            {
                Email = $"match{i}@example.test",
                NormalizedEmail = $"MATCH{i}@EXAMPLE.TEST",
                FullName = $"Investor {i}",
                PrimaryRole = PrimaryRole.Investor
            }).ToList();
            db.UserAccounts.AddRange(users);
            await db.SaveChangesAsync();
            var profiles = users.Select(u => new RiseUp.Entities.Investors.InvestorProfile
            {
                AccountId = u.Id,
                DisplayName = u.FullName,
                VerificationStatus = VerificationStatus.Verified,
                VerifiedUntilUtc = h.Clock.UtcNow.AddDays(1)
            }).ToList();
            db.InvestorProfiles.AddRange(profiles);
            await db.SaveChangesAsync();
            var target = profiles.MaxBy(i => i.Id)!;
            target.AnyIndustry = target.AnyStage = true;
            target.Bio = startup.Tagline;
            await db.SaveChangesAsync();
            return target.Id;
        });
        var matches = await h.Run<IMatchingFacade, MatchList>(x => x.RecommendInvestorsForStartupAsync(owner, 1));
        Assert.Equal(last, Assert.Single(matches.Items).Id);
    }

    [Fact]
    public async Task InvitationToHiddenStartupLeavesAllowanceUntouched()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var investor = await h.Imran();
        await h.Db(async db =>
        {
            var startup = await db.Startups.SingleAsync(s => s.Id == owner.StartupId);
            startup.PublicationStatus = PublicationStatus.Hidden;
            return await db.SaveChangesAsync();
        });
        Task<int> Used() => h.Run<IConnectionRequestFacade, int>(f => f.InvitationsUsedTodayAsync(investor.InvestorId!.Value));
        var before = await Used();
        var result = await h.Run<IConnectionRequestFacade, Result<int>>(f => f.SendInvitationAsync(investor, owner.StartupId!.Value, null, "hidden"));
        Assert.Equal(ErrorCodes.Validation, result.Error.Code);
        Assert.Equal(before, await Used());
    }

    [Fact]
    public async Task UpdatingProfileGoalFromAskIsExplicit()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        Task<decimal> Goal() => h.Db(db => db.Startups.Where(s => s.Id == owner.StartupId).Select(s => s.FundingGoalBdt).SingleAsync());
        var before = await Goal();
        var ask = new AskInput(712345.75m, FundingInstrument.Equity, 5000000, 0, 12, 25000, [new("Product", 100)]);
        Task<Result> Save(bool update) => h.Run<IPitchPackageFacade, Result>(p => p.SaveAskAsync(owner, ask with { UpdateStartupGoal = update }));
        Assert.True((await Save(false)).IsSuccess);
        Assert.Equal(before, await Goal());
        Assert.True((await Save(true)).IsSuccess);
        Assert.Equal(ask.AmountBdt, await Goal());
    }

    [Fact]
    public async Task ScheduledWorkerContinuesAfterVerificationFailure()
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var services = new ServiceCollection();
        var failed = false;
        services.AddScoped<IVerificationFacade>(_ =>
        {
            failed = true;
            throw new InvalidOperationException("Simulated verification outage");
        });
        services.AddScoped<RiseUp.Facade.Media.IMediaFacade>(_ =>
        {
            completed.TrySetResult();
            throw new InvalidOperationException("Last queue reached");
        });
        await using var provider = services.BuildServiceProvider();
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jobs:IntervalSeconds"] = "1" }).Build();
        using var worker = new ScheduledJobs(provider.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ScheduledJobs>.Instance, settings);
        await worker.StartAsync(default);
        try
        {
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(failed);
        }
        finally { await worker.StopAsync(default); }
    }
}

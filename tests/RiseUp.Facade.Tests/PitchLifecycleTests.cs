using Microsoft.Extensions.DependencyInjection;
using RiseUp.Entities.Abstractions;
using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Facade.Common;
using RiseUp.Facade.ConnectionRequests;
using RiseUp.Facade.Pitching;
using RiseUp.Facade.Profiles;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public class PitchLifecycleTests
{
    [Theory]
    [InlineData("seed:r4")]
    [InlineData("seed:r3")]
    public async Task InboxBadgeAndDecisionAgreeAtDeadlineBeforeExpiryWorker(string key)
    {
        await using var h = await TestHost.CreateAsync();
        var r = await h.Db(db => db.ConnectionRequests.SingleAsync(x => x.IdempotencyKey == key));
        var recipient = r.Type == RequestType.Pitch ? await h.Investor() : await h.Founder();
        Task<int> Badge() => h.Run<IProfileFacade, int>(async f => (await f.GetShellAsync(recipient)).PendingBadge);
        Task<RequestDto> Inbox() => h.Run<IConnectionRequestFacade, RequestDto>(async f =>
            (await f.ListForActorAsync(recipient)).Single(x => x.Id == r.Id));
        h.Clock.UtcNow = r.ExpiresAtUtc.AddTicks(-1);
        Assert.Equal(RequestStatus.Pending, (await Inbox()).Status);
        var count = await Badge();
        Assert.True(count > 0);
        h.Clock.UtcNow = r.ExpiresAtUtc;
        Assert.Equal(RequestStatus.Expired, (await Inbox()).Status);
        Assert.Equal(count - 1, await Badge());
        if (r.Type == RequestType.Pitch)
        {
            var sender = await h.SignIn("hello@takaledger.example");
            var sent = await h.Run<IPitchRoomFacade, IReadOnlyList<SentPitchDto>>(f => f.ListSentAsync(sender));
            Assert.Equal(RequestStatus.Expired, sent.Single(x => x.RequestId == r.Id).Status);
        }
        Assert.Equal(RequestStatus.Pending, await h.Db(db => db.ConnectionRequests.Where(x => x.Id == r.Id).Select(x => x.Status).SingleAsync()));
        var late = await h.Run<IConnectionRequestFacade, Result>(f => f.RespondAsync(recipient, r.Id, true, null));
        Assert.Equal(ErrorCodes.NotPending, late.Error.Code);
        var expired = await h.Db(db => db.ConnectionRequests.SingleAsync(x => x.Id == r.Id));
        Assert.Equal(RequestStatus.Expired, expired.Status);
        Assert.Equal(r.ExpiresAtUtc, expired.DecidedAtUtc);
    }

    [Fact]
    public async Task OlderOpenPitchStaysActionableAndOnlyCurrentRecipientCanDecide()
    {
        await using var h = await TestHost.CreateAsync();
        var investor = await h.Investor();
        var pitch = await h.Db(async db =>
        {
            var original = await db.ConnectionRequests.SingleAsync(r => r.IdempotencyKey == "seed:r4");
            db.ConnectionRequests.AddRange(Enumerable.Range(1, 201).Select(i => new ConnectionRequest
            {
                StartupId = original.StartupId, InvestorId = original.InvestorId, Type = RequestType.Invitation,
                Status = RequestStatus.Cancelled, SentAtUtc = h.Clock.UtcNow, ExpiresAtUtc = h.Clock.UtcNow.AddDays(14),
                IdempotencyKey = $"history-{i}"
            }));
            await db.SaveChangesAsync();
            return original;
        });
        var inbox = await h.Run<IConnectionRequestFacade, IReadOnlyList<RequestDto>>(f => f.ListForActorAsync(investor));
        Assert.Equal(RequestStatus.Pending, inbox.Single(r => r.Id == pitch.Id).Status);
        Task<Result> Decline(Actor who, int length) => h.Run<IConnectionRequestFacade, Result>(
            f => f.RespondAsync(who, pitch.Id, false, new string('a', length)));
        Assert.Equal(ErrorCodes.Forbidden, (await Decline(investor with { AccountId = (await h.Imran()).AccountId }, 5)).Error.Code);
        Assert.Equal(ErrorCodes.Validation, (await Decline(investor, 301)).Error.Code);
        Assert.True((await Decline(investor, 300)).IsSuccess);
        Assert.Equal(ErrorCodes.NotPending, (await Decline(investor, 5)).Error.Code);
        Assert.Equal(300, (await h.Db(db => db.ConnectionRequests.SingleAsync(r => r.Id == pitch.Id))).DecisionNote!.Length);
    }

    private sealed class Reviewer(SafetyOutcome outcome) : IContentSafetyModel
    {
        public Func<Task> DuringReview { get; set; } = () => Task.CompletedTask;
        public async Task<ContentSafetyResult> CheckAsync(string purpose, string text, CancellationToken ct = default)
        {
            await DuringReview();
            return new(outcome, null, "review-fixture");
        }
    }

    private const string Note = "We are expanding our freight network and seeking a seed partner for our next depot.";

    [Theory]
    [InlineData(SafetyOutcome.Approve)]
    [InlineData(SafetyOutcome.Reject)]
    [InlineData(SafetyOutcome.Unavailable)]
    public async Task DraftEditedDuringReviewSurvivesWithoutAChargeOrStaleDecision(SafetyOutcome outcome)
    {
        var reviewer = new Reviewer(outcome);
        await using var h = await TestHost.CreateAsync(configure: services => services.AddSingleton<IContentSafetyModel>(reviewer));
        var owner = await h.Founder();
        var investor = await h.Imran();
        var id = (await h.Run<IConnectionRequestFacade, Result<int>>(f => f.SaveDraftAsync(owner, investor.InvestorId, Note, null))).Value;
        const string updated = "We have new numbers from the latest depot. Please review the new plan.";
        reviewer.DuringReview = async () =>
        {
            var edit = await h.Run<IConnectionRequestFacade, Result<int>>(f => f.SaveDraftAsync(owner, investor.InvestorId, updated, id));
            Assert.True(edit.IsSuccess);
        };
        var before = await h.Db(db => db.TokenLedger.CountAsync());
        var send = await h.Run<IConnectionRequestFacade, Result<int>>(f => f.SendPitchAsync(owner,
            new(investor.InvestorId!.Value, Note, "edited-draft", id)));
        Assert.Equal(ErrorCodes.Conflict, send.Error.Code);
        var draft = await h.Db(db => db.PitchDrafts.SingleAsync(d => d.Id == id));
        Assert.Equal(updated, draft.Text);
        Assert.Equal(ModerationState.None, draft.State);
        Assert.Equal(before, await h.Db(db => db.TokenLedger.CountAsync()));
        Assert.False(await h.Db(db => db.ConnectionRequests.AnyAsync(r => r.StartupId == owner.StartupId && r.InvestorId == investor.InvestorId)));
    }

    [Fact]
    public async Task SelectedFilesMustStillBeAvailableAndAnEmptySelectionSharesNone()
    {
        var reviewer = new Reviewer(SafetyOutcome.Approve);
        await using var h = await TestHost.CreateAsync(configure: services => services.AddSingleton<IContentSafetyModel>(reviewer));
        var owner = await h.Founder();
        var investor = await h.Imran();
        var package = await h.Db(db => db.PitchPackages.Include(p => p.Documents).SingleAsync(p => p.StartupId == owner.StartupId));
        var selected = package.Documents.First();
        var before = await h.Db(db => db.TokenLedger.CountAsync());
        reviewer.DuringReview = () => h.Db(async db =>
        {
            (await db.MediaAssets.SingleAsync(a => a.Id == selected.MediaId)).ScanStatus = ScanStatus.Pending;
            return await db.SaveChangesAsync();
        });
        Task<Result<int>> Send(int[]? ids) => h.Run<IConnectionRequestFacade, Result<int>>(f =>
            f.SendPitchAsync(owner, new(investor.InvestorId!.Value, Note, "review-files", null, ids)));
        Assert.Equal(ErrorCodes.Validation, (await Send([selected.Id])).Error.Code);
        reviewer.DuringReview = () => Task.CompletedTask;
        Assert.Equal(ErrorCodes.Validation, (await Send([int.MaxValue])).Error.Code);
        Assert.Equal(before, await h.Db(db => db.TokenLedger.CountAsync()));
        var sent = await Send(null);
        Assert.True(sent.IsSuccess, sent.Error.Message);
        Assert.Empty((await h.Db(db => db.ConnectionRequests.SingleAsync(r => r.Id == sent.Value))).AttachedDocuments);
        Assert.Equal(before + 1, await h.Db(db => db.TokenLedger.CountAsync()));
    }

    [Fact]
    public async Task ADecisionDuringDiscussionPreventsStaleQuestionsAndAnswers()
    {
        await using var h = await TestHost.CreateAsync();
        var investor = await h.Investor();
        var founder = await h.SignIn("hello@takaledger.example");
        var pitch = await h.Db(db => db.ConnectionRequests.SingleAsync(r => r.IdempotencyKey == "seed:r4"));
        Assert.True((await h.Run<IPitchRoomFacade, Result>(f => f.AskAsync(investor, pitch.Id, "How did that change this month?"))).IsSuccess);
        var question = await h.Db(db => db.PitchQuestions.FirstAsync(q => q.RequestId == pitch.Id && q.Answer == null));
        using var ask = h.Services.CreateScope();
        using var answer = h.Services.CreateScope();
        // Both sessions read the open version before the investor's decision commits.
        foreach (var scope in new[] { ask, answer })
            await scope.ServiceProvider.GetRequiredService<IConnectionRepository>().GetByIdAsync(pitch.Id);
        Assert.True((await h.Run<IConnectionRequestFacade, Result>(f => f.RespondAsync(investor, pitch.Id, false, null))).IsSuccess);
        var staleAsk = await ask.ServiceProvider.GetRequiredService<IPitchRoomFacade>().AskAsync(investor, pitch.Id, "One more question?");
        var staleAnswer = await answer.ServiceProvider.GetRequiredService<IPitchRoomFacade>().AnswerAsync(founder, question.Id, "One more answer.");
        Assert.Equal(ErrorCodes.Conflict, staleAsk.Error.Code);
        Assert.Equal(ErrorCodes.Conflict, staleAnswer.Error.Code);
        Assert.False(await h.Db(db => db.PitchQuestions.AnyAsync(q => q.RequestId == pitch.Id && q.Text == "One more question?")));
        Assert.Null((await h.Db(db => db.PitchQuestions.SingleAsync(q => q.Id == question.Id))).Answer);
        Assert.Equal(RequestStatus.Rejected, (await h.Db(db => db.ConnectionRequests.SingleAsync(r => r.Id == pitch.Id))).Status);
    }

    [Fact]
    public async Task InvalidInvitationReferencesAndStaleAccountsDoNotConsumeQuota()
    {
        await using var h = await TestHost.CreateAsync();
        var investor = await h.Imran();
        var founder = await h.Founder();
        var stale = investor with { AccountId = (await h.Investor()).AccountId };
        Task<Result<int>> Invite(Actor actor, string key) => h.Run<IConnectionRequestFacade, Result<int>>(f =>
            f.SendInvitationAsync(actor, founder.StartupId!.Value, null, key));
        Task<int> Used() => h.Run<IConnectionRequestFacade, int>(f => f.InvitationsUsedTodayAsync(investor.InvestorId!.Value));
        var before = await Used();
        Assert.Equal(ErrorCodes.Validation, (await Invite(investor, " ")).Error.Code);
        Assert.Equal(ErrorCodes.Validation, (await Invite(investor, new string('a', 100))).Error.Code);
        Assert.Equal(ErrorCodes.Forbidden, (await Invite(stale, "stale")).Error.Code);
        Assert.Equal(before, await Used());
        Assert.True((await Invite(investor, "valid")).IsSuccess);
        Assert.True((await Invite(investor, "valid")).IsFailure);
        Assert.Equal(before + 1, await Used());
        Assert.Empty(await h.Run<IConnectionRequestFacade, IReadOnlyList<RequestDto>>(f => f.ListForActorAsync(stale)));
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Facade.Conversations;
using RiseUp.Facade.Pitching;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public class ConnectedWorkflowTests
{
    private sealed class Scanner : IMalwareScanner
    {
        public Func<Task> DuringScan { get; set; } = () => Task.CompletedTask;
        public async Task<ScanVerdict> ScanAsync(Stream content, CancellationToken ct = default)
        {
            await DuringScan();
            return ScanVerdict.Clean;
        }
    }

    [Fact]
    public async Task TeamRemovalDuringScanStopsDeliveryAndNotifications()
    {
        var scanner = new Scanner();
        await using var h = await TestHost.CreateAsync(configure: services => services.AddSingleton<IMalwareScanner>(scanner));
        var owner = await h.Founder();
        var member = await h.Team();
        var file = await h.UploadAsync("%PDF-1.4 sample"u8.ToArray(), "review.pdf", "application/pdf");
        scanner.DuringScan = async () =>
        {
            var removed = await h.Run<IConversationFacade, Result>(f => f.SetTeamMembersAsync(owner, 1, []));
            Assert.True(removed.IsSuccess);
        };
        var before = await h.Db(db => db.Notifications.CountAsync());
        var sent = await h.Run<IConversationFacade, Result<MessageDto>>(f => f.SendAsync(member, 1, "Quarterly report", file, default));
        Assert.Equal(ErrorCodes.Forbidden, sent.Error.Code);
        Assert.False(await h.Db(db => db.Messages.AnyAsync(m => m.Body == "Quarterly report")));
        Assert.False(await h.Db(db => db.MediaAssets.AnyAsync(m => m.StorageKey == file.StorageKey)));
        Assert.Equal(before, await h.Db(db => db.Notifications.CountAsync()));
    }

    [Fact]
    public async Task BlockPreventsEditsAndRepeatedDeletionKeepsOneMarkerAndAudit()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var investor = await h.Investor();
        var sent = await h.Run<IConversationFacade, Result<MessageDto>>(f => f.SendAsync(owner, 1, "Original"));
        var id = sent.Value!.Id;
        Assert.True((await h.Run<IConversationFacade, Result>(f => f.SetBlockedAsync(investor, 1, true))).IsSuccess);
        var chat = await h.Run<IConversationFacade, Result<ConversationDto>>(f => f.GetAsync(owner, 1));
        var message = chat.Value!.Messages.Single(m => m.Id == id);
        Assert.False(message.CanEdit);
        Assert.True(message.CanDelete);
        var edit = await h.Run<IConversationFacade, Result>(f => f.EditAsync(owner, id, "Changed"));
        Assert.Equal(ErrorCodes.MessagingDisabled, edit.Error.Code);
        Assert.Equal("Original", await h.Db(db => db.Messages.Where(m => m.Id == id).Select(m => m.Body).SingleAsync()));
        var now = h.Clock.UtcNow;
        for (var i = 0; i < 2; i++)
        {
            Assert.True((await h.Run<IConversationFacade, Result>(f => f.DeleteAsync(owner, id))).IsSuccess);
            h.Clock.Advance(TimeSpan.FromMinutes(1));
        }
        Assert.Equal(now, await h.Db(db => db.Messages.Where(m => m.Id == id).Select(m => m.DeletedAtUtc).SingleAsync()));
        Assert.Equal(1, await h.Db(db => db.AdminAudit.CountAsync(a => a.Target == $"conversation:1/message:{id}")));
    }

    [Fact]
    public async Task BlockPausesMeetingConfirmationAndUnblockRestoresIt()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var investor = await h.Investor();
        var start = h.Clock.UtcNow.AddDays(1);
        var proposal = await h.Run<IMeetingFacade, Result<int>>(f => f.ProposeAsync(owner, 1, [start], "Demo"));
        Task<bool> CanAccept() => h.Run<IMeetingFacade, bool>(async f => (await f.ListAsync(investor, 1)).Single(m => m.Id == proposal.Value).CanAccept);
        Assert.True(await CanAccept());
        Assert.True((await h.Run<IConversationFacade, Result>(f => f.SetBlockedAsync(owner, 1, true))).IsSuccess);
        Assert.False(await CanAccept());
        Assert.True((await h.Run<IMeetingFacade, Result>(f => f.AcceptAsync(investor, proposal.Value, start))).IsFailure);
        Assert.True((await h.Run<IConversationFacade, Result>(f => f.SetBlockedAsync(owner, 1, false))).IsSuccess);
        Assert.True(await CanAccept());
    }

    [Fact]
    public async Task StaleConfirmationCannotReplaceCancellationOrPublishAnotherNotice()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var investor = await h.Investor();
        var start = h.Clock.UtcNow.AddHours(2);
        var proposal = await h.Run<IMeetingFacade, Result<int>>(f => f.ProposeAsync(owner, 1, [start], "Demo"));
        using var stale = h.Services.CreateScope();
        var repository = stale.ServiceProvider.GetRequiredService<IMeetingRepository>();
        var pending = await repository.GetByIdAsync(proposal.Value);
        Assert.Equal(MeetingStatus.Proposed, pending!.Status);
        Assert.True((await h.Run<IMeetingFacade, Result>(f => f.CancelAsync(owner, proposal.Value))).IsSuccess);
        var before = await h.Db(db => db.Notifications.CountAsync());
        var late = await stale.ServiceProvider.GetRequiredService<IMeetingFacade>().AcceptAsync(investor, proposal.Value, start);
        Assert.True(late.IsFailure);
        Assert.False(await repository.TryTransitionAsync(proposal.Value, pending.Status, MeetingStatus.Confirmed, start,
            h.Clock.UtcNow, default));
        var meeting = await h.Db(db => db.Meetings.SingleAsync(m => m.Id == proposal.Value));
        Assert.Equal(MeetingStatus.Cancelled, meeting.Status);
        Assert.Null(meeting.ConfirmedSlotUtc);
        Assert.Equal(before, await h.Db(db => db.Notifications.CountAsync()));
    }
}

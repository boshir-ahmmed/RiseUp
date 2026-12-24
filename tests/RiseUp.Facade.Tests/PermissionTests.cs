using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Facade.Common;
using RiseUp.Facade.ConfidentialDocuments;
using RiseUp.Facade.Conversations;
using RiseUp.Facade.Pitching;
using RiseUp.Facade.TeamAccounts;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public class PermissionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyInitiatorCanLiftBlockAndOwnerCanRevokeDuringPause(bool founderBlocks)
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var investor = await h.Investor();
        var other = await h.Imran();
        var team = await h.Team();
        var investorId = investor.InvestorId!.Value;
        var chatId = await h.Db(db => db.Conversations.Where(c => c.StartupId == owner.StartupId && c.InvestorId == investorId).Select(c => c.Id).SingleAsync());
        var doc = (await h.Run<IDocumentFacade, Result<int>>(f => f.RegisterUploadAsync(owner, "report.pdf", DocumentKind.Supporting, 500, Guid.NewGuid().ToString("N")))).Value;
        await h.Db(async db =>
        {
            var file = await db.PrivateDocuments.SingleAsync(d => d.Id == doc);
            file.ScanStatus = ScanStatus.Clean;
            file.Kind = DocumentKind.Financial;
            return await db.SaveChangesAsync();
        });

        Task<Result> Block(Actor actor, bool block) => h.Run<IConversationFacade, Result>(f => f.SetBlockedAsync(actor, chatId, block));
        Task<Result> Grant(int id) => h.Run<IDocumentFacade, Result>(f => f.GrantAsync(owner, doc, id));
        Task<bool> Listed() => h.Run<IDocumentFacade, bool>(async f => (await f.ListSharedWithMeAsync(investor)).Any(d => d.Id == doc));
        Task<Result> Accept() => h.Run<IDocumentFacade, Result>(f => f.AcceptNdaAsync(investor, doc, NdaAgreement.Version, default));
        Task<Result<(string, string)>> Download() => h.Run<IDocumentFacade, Result<(string, string)>>(f => f.AuthorizeDownloadAsync(investor, doc));

        Assert.Equal(ErrorCodes.NotConnected, (await Grant(other.InvestorId!.Value)).Error.Code);
        Assert.True((await Grant(investorId)).IsSuccess);
        Assert.True(await Listed());
        Assert.Equal("nda_required", (await Download()).Error.Code);
        var initiator = founderBlocks ? owner : investor;
        var recipient = founderBlocks ? investor : owner;
        Assert.True((await Block(team, true)).IsFailure);
        Assert.True((await Block(initiator, true)).IsSuccess);
        Assert.True((await Block(recipient, true)).IsFailure);
        Assert.True((await Block(recipient, false)).IsFailure);
        Assert.False(await Listed());
        Assert.True((await Accept()).IsFailure);
        Assert.Equal(ErrorCodes.ForbiddenDocument, (await Download()).Error.Code);
        Assert.True((await Grant(investorId)).IsFailure);
        Assert.True((await Block(initiator, false)).IsSuccess);
        Assert.True(await Listed());
        Assert.True((await Accept()).IsSuccess);
        Assert.True((await Download()).IsSuccess);
        Assert.True((await Block(initiator, true)).IsSuccess);
        Assert.Equal(ErrorCodes.ForbiddenDocument, (await Download()).Error.Code);
        Assert.True((await h.Run<IDocumentFacade, Result>(f => f.RevokeAsync(owner, doc, investorId))).IsSuccess);
        Assert.True((await Block(initiator, false)).IsSuccess);
        Assert.False(await Listed());
        Assert.Equal(ErrorCodes.ForbiddenDocument, (await Download()).Error.Code);
    }

    [Fact]
    public async Task ChatMeetingsAndCalendarRequireCurrentAccountAndGroup()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var investor = await h.Investor();
        var team = await h.Team();
        var chatId = await h.Db(db => db.Conversations.Where(c => c.StartupId == owner.StartupId && c.InvestorId == investor.InvestorId).Select(c => c.Id).SingleAsync());
        var slot = h.Clock.UtcNow.AddDays(2);
        var meeting = await h.Run<IMeetingFacade, Result<int>>(f => f.ProposeAsync(owner, chatId, [slot], "Team review"));
        Assert.True(meeting.IsSuccess);
        Assert.True((await h.Run<IMeetingFacade, Result>(f => f.AcceptAsync(investor, meeting.Value, slot))).IsSuccess);

        async Task Check(Actor actor, bool allowed)
        {
            Assert.Equal(allowed, await h.Run<IConversationFacade, bool>(f => f.CanAccessAsync(actor, chatId)));
            Assert.Equal(allowed, await h.Run<IConversationFacade, bool>(async f => (await f.ListAsync(actor)).Any(c => c.Id == chatId)));
            Assert.Equal(allowed, await h.Run<IMeetingFacade, bool>(async f => (await f.ListAsync(actor, chatId)).Any(m => m.Id == meeting.Value)));
            Assert.Equal(allowed, await h.Run<IMeetingFacade, bool>(async f => (await f.GetCalendarAsync(actor, meeting.Value)).IsSuccess));
        }

        await Check(team, true);
        var staleOwner = owner with { AccountId = (await h.PendingFounder()).AccountId };
        await Check(staleOwner, false);
        await Check(investor with { AccountId = (await h.Imran()).AccountId }, false);
        await Check(team with { StartupId = (await h.PendingFounder()).StartupId }, false);
        Assert.Empty(await h.Run<ITeamAccountFacade, IReadOnlyList<TeamAccountDto>>(f => f.ListAsync(staleOwner)));
        Assert.True((await h.Run<ITeamAccountFacade, Result>(f => f.DeactivateAsync(staleOwner, team.TeamAccountId!.Value))).IsFailure);
        Assert.True((await h.Run<IConversationFacade, Result>(f => f.SetTeamMembersAsync(staleOwner, chatId, []))).IsFailure);
        Assert.True((await h.Run<IConversationFacade, Result>(f => f.SetTeamMembersAsync(owner, chatId, []))).IsSuccess);
        await Check(team, false);
        Assert.True((await h.Run<IConversationFacade, Result>(f => f.SetTeamMembersAsync(owner, chatId, [team.TeamAccountId!.Value]))).IsSuccess);
        await Check(team, true);
        // Older data can still contain a membership after the team account was deactivated.
        await h.Db(async db =>
        {
            (await db.TeamAccounts.SingleAsync(t => t.Id == team.TeamAccountId)).Status = TeamAccountStatus.Deactivated;
            return await db.SaveChangesAsync();
        });
        await Check(team, false);
        await Check(investor, true);
        await Check(owner, true);
    }
}

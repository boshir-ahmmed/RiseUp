using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Facade.Common;
using RiseUp.Facade.ConfidentialDocuments;
using RiseUp.Facade.Conversations;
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
}

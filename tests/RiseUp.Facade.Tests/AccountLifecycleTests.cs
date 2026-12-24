using Microsoft.EntityFrameworkCore;
using RiseUp.DataAccess.Seed;
using RiseUp.Entities.Common;
using RiseUp.Facade.Conversations;
using RiseUp.Facade.TeamAccounts;
using RiseUp.Facade.Identity;
using RiseUp.Facade.Pitching;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public class AccountLifecycleTests
{
    private const string Email = "sadia@padmavc.example";
    private const string NewPassword = "UpdatedPass123";

    private static async Task<string> RequestReset(TestHost h, string email = Email) =>
        (await h.Run<IAccountFacade, Result<string>>(a => a.RequestPasswordResetAsync(email))).Value!;

    private static Task<Result> Reset(TestHost h, string token, string password = NewPassword) =>
        h.Run<IAccountFacade, Result>(a => a.ResetPasswordAsync(token, password));

    [Fact]
    public async Task DuplicateStartupRegistrationReservesNeitherContactNorVerificationEmail()
    {
        await using var h = await TestHost.CreateAsync();
        var registration = new RegisterRequest(PrimaryRole.Founder, "New Owner", "new@routes.example",
            "01712345678", NewPassword, true, "  nODi freight  ");
        var before = await h.Db(db => db.Outbox.CountAsync());
        var duplicate = await h.Run<IAccountFacade, Result<RegisteredAccount>>(a => a.RegisterAsync(registration));
        Assert.Equal(ErrorCodes.Conflict, duplicate.Error.Code);
        Assert.Equal(before, await h.Db(db => db.Outbox.CountAsync()));
        Assert.True((await h.Run<IAccountFacade, Result<RegisteredAccount>>(a =>
            a.RegisterAsync(registration with { StartupName = "New Routes" }))).IsSuccess);
    }

    [Fact]
    public async Task VerificationEndsAtTheExactExpiryTime()
    {
        await using var h = await TestHost.CreateAsync();
        var registration = await h.Run<IAccountFacade, Result<RegisteredAccount>>(a => a.RegisterAsync(
            new(PrimaryRole.Investor, "New Investor", "test@routes.example", "01712345678", NewPassword, true)));
        h.Clock.Advance(TimeSpan.FromDays(2));
        var result = await h.Run<IAccountFacade, Result>(a => a.VerifyEmailAsync(registration.Value!.EmailVerificationToken));
        Assert.Equal(ErrorCodes.TokenInvalid, result.Error.Code);
        Assert.False(await h.Db(db => db.UserAccounts.Where(u => u.Id == registration.Value!.AccountId).Select(u => u.EmailVerified).SingleAsync()));
    }

    [Fact]
    public async Task ResetEndsAtTheExactExpiryTime()
    {
        await using var h = await TestHost.CreateAsync();
        var token = await RequestReset(h);
        h.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(ErrorCodes.TokenInvalid, (await Reset(h, token)).Error.Code);
    }

    [Fact]
    public async Task SuccessfulResetClosesOutstandingLinksForThisAccountOnly()
    {
        await using var h = await TestHost.CreateAsync();
        var earlier = await RequestReset(h);
        var other = await RequestReset(h, "imran@angel.example");
        var latest = await RequestReset(h);
        Assert.True((await Reset(h, latest)).IsSuccess);
        Assert.Equal(ErrorCodes.TokenInvalid, (await Reset(h, earlier, "AnotherPass123")).Error.Code);
        Assert.True((await Reset(h, other)).IsSuccess);
        Assert.True((await h.Run<IAccountFacade, Result<SignedInUser>>(a => a.SignInAsync(Email, NewPassword))).IsSuccess);
    }

    [Fact]
    public async Task PasswordChangeClosesPreviouslyIssuedRecoveryLinks()
    {
        await using var h = await TestHost.CreateAsync();
        var investor = await h.Investor();
        var link = await RequestReset(h);
        Assert.True((await h.Run<IAccountFacade, Result>(a =>
            a.ChangePasswordAsync(investor, DemoDataSeeder.DemoPassword, NewPassword))).IsSuccess);
        Assert.Equal(ErrorCodes.TokenInvalid, (await Reset(h, link)).Error.Code);
    }

    [Fact]
    public async Task SuccessfulRecoveryClearsPasswordLockout()
    {
        await using var h = await TestHost.CreateAsync();
        for (int i = 0; i < 5; i++)
            await h.Run<IAccountFacade, Result<SignedInUser>>(a => a.SignInAsync(Email, "incorrect"));
        Assert.True((await Reset(h, await RequestReset(h))).IsSuccess);
        Assert.True((await h.Run<IAccountFacade, Result<SignedInUser>>(a => a.SignInAsync(Email, NewPassword))).IsSuccess);
    }

    [Fact]
    public async Task ClosureCancelsRecoveryAndDoesNotRestoreTheErasedPassword()
    {
        await using var h = await TestHost.CreateAsync();
        var investor = await h.Investor();
        var token = await RequestReset(h);
        Assert.True((await h.Run<IAccountFacade, Result>(a => a.DeleteAccountAsync(investor, "DELETE"))).IsSuccess);
        Assert.Equal(ErrorCodes.TokenInvalid, (await Reset(h, token)).Error.Code);
        Assert.Empty(await h.Db(db => db.UserAccounts.Where(a => a.Id == investor.AccountId).Select(a => a.PasswordHash).SingleAsync()));
        Assert.Empty(await RequestReset(h, $"deleted-{investor.AccountId}@invalid"));
    }

    [Fact]
    public async Task AdminRecoveryPreservesSecondFactorLockout()
    {
        await using var h = await TestHost.CreateAsync();
        const string email = "finance@riseup.example";
        var login = await h.Run<IAccountFacade, Result<SignedInUser>>(a => a.SignInAsync(email, DemoDataSeeder.DemoPassword));
        var user = login.Value!;
        for (int i = 0; i < 5; i++)
            await h.Run<IAccountFacade, Result>(a => a.VerifyMfaAsync(user.AccountId!.Value, user.MfaChallenge!, "invalid"));
        Assert.True((await Reset(h, await RequestReset(h, email))).IsSuccess);
        var retry = await h.Run<IAccountFacade, Result<SignedInUser>>(a => a.SignInAsync(email, NewPassword));
        Assert.Equal(ErrorCodes.AccountLocked, retry.Error.Code);
    }

    [Fact]
    public async Task SuspendedAccountCannotUseExistingLinksOrQueueMoreMail()
    {
        await using var h = await TestHost.CreateAsync();
        var link = await RequestReset(h);
        await h.Db(async db =>
        {
            (await db.UserAccounts.SingleAsync(u => u.Email == Email)).IsSuspended = true;
            return await db.SaveChangesAsync();
        });
        var before = await h.Db(db => db.Outbox.CountAsync());
        Assert.Empty(await RequestReset(h));
        Assert.Equal(before, await h.Db(db => db.Outbox.CountAsync()));
        Assert.Equal(ErrorCodes.TokenInvalid, (await Reset(h, link)).Error.Code);
    }

    [Fact]
    public async Task ReactivatingWithoutRestoreKeepsOldSessionsAndAssignmentsClosed()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var member = await h.Team();
        var id = member.TeamAccountId!.Value;
        var oldVersion = await h.Db(db => db.TeamAccounts.Where(t => t.Id == id).Select(t => t.SessionVersion).SingleAsync());
        Assert.True((await h.Run<ITeamAccountFacade, Result>(a => a.DeactivateAsync(owner, id))).IsSuccess);
        foreach (var login in new[] { "rafi.ops", "rafi@nodifreight.example" })
            Assert.True((await h.Run<IAccountFacade, Result<SignedInUser>>(a => a.SignInAsync(login, DemoDataSeeder.DemoPassword))).IsFailure);
        Assert.True((await h.Run<ITeamAccountFacade, Result>(a => a.ReactivateAsync(owner, id, false))).IsSuccess);
        Assert.False(await h.Run<IAccountFacade, bool>(a => a.IsTeamSessionCurrentAsync(id, oldVersion)));
        var fresh = await h.Team();
        Assert.Empty(await h.Run<IConversationFacade, IReadOnlyList<ConversationSummaryDto>>(a => a.ListAsync(fresh)));
    }

    [Theory]
    [InlineData("startup")]
    [InlineData("investor")]
    [InlineData("team")]
    public async Task ClosureHidesAuthorIdentityInInboxAndHistoryWhilePreservingText(string kind)
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder();
        var investor = await h.Investor();
        var member = await h.Team();
        var viewer = kind == "investor" ? founder : investor;
        var author = kind == "investor" ? investor : member;
        const string text = "Quarterly review completed";
        var sent = await h.Run<IConversationFacade, Result<MessageDto>>(a => a.SendAsync(author, 1, text));
        Assert.True(sent.IsSuccess, sent.Error.Message);
        Task<ConversationDto> Read() => h.Run<IConversationFacade, ConversationDto>(async a => (await a.GetAsync(viewer, 1)).Value!);
        Task<ConversationSummaryDto> Preview() => h.Run<IConversationFacade, ConversationSummaryDto>(async a =>
            (await a.ListAsync(viewer)).Single(c => c.Id == 1));
        Assert.StartsWith(author.Name + ": ", (await Preview()).LastMessage);
        if (kind == "team")
            Assert.True((await h.Run<ITeamAccountFacade, Result>(a => a.DeleteAsync(founder, member.TeamAccountId!.Value))).IsSuccess);
        else
            Assert.True((await h.Run<IAccountFacade, Result>(a => a.DeleteAccountAsync(kind == "investor" ? investor : founder, "DELETE"))).IsSuccess);
        var history = await Read();
        var message = Assert.Single(history.Messages, m => m.Id == sent.Value!.Id);
        Assert.Equal(text, message.Body);
        Assert.Equal("Deleted user", message.AuthorName);
        Assert.Null(message.AuthorPhotoUrl);
        Assert.DoesNotContain(history.Members, m => m.Contains(author.Name));
        Assert.Equal("Deleted user: " + text, (await Preview()).LastMessage);
        if (kind == "team") Assert.Null(history.Summary.DisabledReason);
        else Assert.NotNull(history.Summary.DisabledReason);
    }

    [Fact]
    public async Task ClosedConversationRetainsHistoryWithoutMeetingIdentityOrWriteActions()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder();
        var investor = await h.Investor();
        var message = await h.Run<IConversationFacade, Result<MessageDto>>(a => a.SendAsync(founder, 1, "Meeting times?"));
        var proposed = await h.Run<IMeetingFacade, Result<int>>(a =>
            a.ProposeAsync(investor, 1, [h.Clock.UtcNow.AddDays(1)], "Review"));
        Assert.True(proposed.IsSuccess, proposed.Error.Message);
        Assert.True((await h.Run<IAccountFacade, Result>(a => a.DeleteAccountAsync(investor, "DELETE"))).IsSuccess);
        var history = (await h.Run<IConversationFacade, Result<ConversationDto>>(a => a.GetAsync(founder, 1))).Value!;
        Assert.True(history.Summary.Closed);
        Assert.Null(history.ContactEmail);
        Assert.Null(history.ContactPhone);
        Assert.DoesNotContain(history.Messages, m => m.CanEdit || m.CanDelete || m.IsSystem && m.Body.Contains(investor.Name));
        Assert.True((await h.Run<IConversationFacade, Result>(a => a.EditAsync(founder, message.Value!.Id, "Changed"))).IsFailure);
        Assert.True((await h.Run<IConversationFacade, Result>(a => a.DeleteAsync(founder, message.Value!.Id))).IsFailure);
        var meeting = Assert.Single(await h.Run<IMeetingFacade, IReadOnlyList<MeetingDto>>(a => a.ListAsync(founder, 1)), m => m.Id == proposed.Value);
        Assert.Equal("Deleted user", meeting.ProposedByName);
        Assert.False(meeting.CanAccept);
        Assert.False(meeting.CanCancel);
    }
}

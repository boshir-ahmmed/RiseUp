using Microsoft.EntityFrameworkCore;
using RiseUp.DataAccess.Seed;
using RiseUp.Entities.Common;
using RiseUp.Facade.Identity;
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
}

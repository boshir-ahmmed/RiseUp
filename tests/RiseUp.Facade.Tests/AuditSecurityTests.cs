using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RiseUp.AI;
using RiseUp.DataAccess;
using RiseUp.DataAccess.Seed;
using RiseUp.DataAccess.Services;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Facade.Identity;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public class AuditSecurityTests
{
    private static Task<Result<SignedInUser>> Login(TestHost h, string email = "super@riseup.example") =>
        h.Run<IAccountFacade, Result<SignedInUser>>(f => f.SignInAsync(email, DemoDataSeeder.DemoPassword));
    private static Task<Result> Verify(TestHost h, SignedInUser user, string code = "123456") =>
        h.Run<IAccountFacade, Result>(f => f.VerifyMfaAsync(user.AccountId!.Value, user.MfaChallenge!, code));

    [Fact]
    public async Task MfaChallengeExpiresAndCannotBeReplayedOrTransferred()
    {
        await using var h = await TestHost.CreateAsync();
        var user = (await Login(h)).Value!;
        var other = (await Login(h, "finance@riseup.example")).Value!;
        Assert.True((await Verify(h, user with { AccountId = other.AccountId })).IsFailure);
        Assert.True((await Verify(h, user)).IsSuccess);
        Assert.True((await Verify(h, user)).IsFailure);
        var expired = (await Login(h)).Value!;
        h.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(ErrorCodes.TokenInvalid, (await Verify(h, expired)).Error.Code);
    }

    [Fact]
    public async Task MfaLockoutSurvivesFreshPasswordSignins()
    {
        await using var h = await TestHost.CreateAsync();
        var first = (await Login(h)).Value!;
        for (var i = 0; i < 5; i++)
        {
            var user = (await Login(h)).Value!;
            var result = await Verify(h, user, "wrong");
            Assert.Equal(i == 4 ? ErrorCodes.AccountLocked : ErrorCodes.InvalidCredentials, result.Error.Code);
        }
        Assert.Equal(ErrorCodes.AccountLocked, (await Login(h)).Error.Code);
        Assert.Equal(ErrorCodes.AccountLocked, (await Verify(h, first)).Error.Code);
        h.Clock.Advance(TimeSpan.FromMinutes(16));
        Assert.True((await Verify(h, (await Login(h)).Value!)).IsSuccess);
        Assert.True((await Verify(h, first)).IsFailure);
    }

    [Fact]
    public async Task RealTotpIsSingleUseAcrossChallengesAndPasswordChangeInvalidatesProof()
    {
        await using var h = await TestHost.CreateAsync();
        h.Clock.UtcNow = DateTime.UnixEpoch.AddSeconds(59);
        await h.Db(async db =>
        {
            var admin = await db.UserAccounts.SingleAsync(a => a.Email == "super@riseup.example");
            admin.MfaSecret = Convert.ToBase64String(Encoding.ASCII.GetBytes("12345678901234567890"));
            return await db.SaveChangesAsync();
        });
        var first = (await Login(h)).Value!;
        Assert.True((await Verify(h, first, "287082")).IsSuccess); // RFC 6238 vector, six digits.
        var second = (await Login(h)).Value!;
        Assert.True((await Verify(h, second, "287082")).IsFailure);
        var actor = await h.Admin("super");
        Assert.True((await h.Run<IAccountFacade, Result>(f => f.ChangePasswordAsync(actor, DemoDataSeeder.DemoPassword, "Changed#2026pass"))).IsSuccess);
        Assert.Equal(ErrorCodes.TokenInvalid, (await Verify(h, second, "287082")).Error.Code);
        Assert.False(await h.Run<IAccountFacade, bool>(f => f.IsAccountSessionCurrentAsync(first.AccountId!.Value, first.SecurityStamp!)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PasswordChangeRequiresCurrentPasswordAndRevokesExistingSessions(bool team)
    {
        await using var h = await TestHost.CreateAsync();
        var actor = team ? await h.Team() : await h.Founder();
        var identifier = team ? "rafi.ops" : "farhan@nodifreight.example";
        var before = (await Login(h, identifier)).Value!;
        Assert.True((await h.Run<IAccountFacade, Result>(f => f.ChangePasswordAsync(actor, "wrong", "Changed#2026pass"))).IsFailure);
        Assert.True((await h.Run<IAccountFacade, Result>(f => f.ChangePasswordAsync(actor, DemoDataSeeder.DemoPassword, "weak"))).IsFailure);
        Assert.True((await h.Run<IAccountFacade, Result>(f => f.ChangePasswordAsync(actor, DemoDataSeeder.DemoPassword, "Changed#2026pass"))).IsSuccess);
        Assert.True((await Login(h, identifier)).IsFailure);
        Assert.True((await h.Run<IAccountFacade, Result<SignedInUser>>(f => f.SignInAsync(identifier, "Changed#2026pass"))).IsSuccess);
        Assert.False(team
            ? await h.Run<IAccountFacade, bool>(f => f.IsTeamSessionCurrentAsync(before.TeamAccountId!.Value, before.TeamSessionVersion))
            : await h.Run<IAccountFacade, bool>(f => f.IsAccountSessionCurrentAsync(before.AccountId!.Value, before.SecurityStamp!)));
    }

    [Fact]
    public async Task ProductionSafetyIsUnavailableAndRejectsExplicitSandbox()
    {
        var services = new ServiceCollection();
        services.AddAi(new ConfigurationBuilder().Build(), isProduction: true);
        using var provider = services.BuildServiceProvider();
        Assert.Equal(SafetyOutcome.Unavailable, (await provider.GetRequiredService<IContentSafetyModel>()
            .CheckAsync("post", "This text is long enough to pass the demo keyword filter.")).Outcome);
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddAi(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Ai:ContentSafetyProvider"] = "Sandbox" }).Build(), true));
    }

    [Fact]
    public async Task BootstrapRequiresRealTotpAndRefusesASecondAdministrator()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var clock = new TestClock(DateTime.UnixEpoch.AddSeconds(59));
        await using var db = new RiseUpDbContext(new DbContextOptionsBuilder<RiseUpDbContext>().UseSqlite(connection).Options, clock);
        await db.Database.EnsureCreatedAsync();
        var passwords = new PasswordHasherAdapter();
        var verifier = new TotpMfaVerifier(Options.Create(new MfaOptions { AllowDemoCodes = false }), clock);
        var bootstrap = new AdminBootstrapper(db, passwords, verifier);
        var secret = Convert.ToBase64String(Encoding.ASCII.GetBytes("12345678901234567890"));
        Assert.True((await bootstrap.CreateAsync("Operator", "operator@example.test", "Strong#2026pass", secret, "000000")).IsFailure);
        Assert.Empty(await db.UserAccounts.ToListAsync());
        Assert.True((await bootstrap.CreateAsync("Operator", "operator@example.test", "Strong#2026pass", secret, "287082")).IsSuccess);
        var admin = await db.UserAccounts.SingleAsync();
        Assert.Equal(AdminRole.SuperAdmin, admin.AdminRole);
        Assert.True(admin.MfaEnabled);
        Assert.True(passwords.Verify(admin.PasswordHash, "Strong#2026pass"));
        Assert.Single(await db.AdminAudit.ToListAsync());
        Assert.True((await bootstrap.CreateAsync("Other", "other@example.test", "Strong#2026pass", secret, "287082")).IsFailure);
        Assert.False(verifier.Verify("malformed", "287082"));
        Assert.False(verifier.Verify(null, "123456"));
    }
}

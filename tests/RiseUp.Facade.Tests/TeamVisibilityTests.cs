using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Facade.Common;
using RiseUp.Facade.Profiles;
using RiseUp.Facade.Startups;
using RiseUp.Facade.TeamAccounts;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public sealed class TeamVisibilityTests
{
    [Fact]
    public async Task OwnerSeesEveryMemberButVisitorsNeedOwnerSelectionAndMemberConsent()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var member = await h.Team();
        var id = member.TeamAccountId!.Value;
        Task<Result> Show(Actor actor, bool show) => h.Run<ITeamAccountFacade, Result>(f => f.SetVisibilityAsync(actor, id, show));
        async Task<StartupDetailDto> Page(Actor viewer) => (await h.Run<IStartupFacade, Result<StartupDetailDto>>(f => f.GetDetailAsync(viewer, owner.StartupId!.Value, viewer.ViewerKey))).Value!;
        async Task<TeamCard> OwnerCard() => (await Page(owner)).Team!.Single(c => c.TeamAccountId == id);
        var initial = (await OwnerCard()).ListingControls!;
        Assert.True(initial.ShowOnStartupPage);
        Assert.False(initial.IsPublic);
        Assert.Equal("Awaiting member approval", initial.Status);
        Assert.DoesNotContain((await Page(Actor.Anonymous)).Team!, c => c.TeamAccountId == id);
        foreach (var unauthorized in new[] { Actor.Anonymous, member, await h.Investor(), await h.PendingFounder() })
            Assert.True((await Show(unauthorized, false)).IsFailure);
        Assert.True((await Show(owner, false)).IsSuccess);
        var privateStatus = (await h.Run<IProfileFacade, Result<MyProfileDto>>(f => f.GetMineAsync(member))).Value!.ListingStatus!;
        Assert.False(privateStatus.OwnerSelected);
        Assert.False(privateStatus.IsPublic);
        Assert.True((await h.Run<ITeamAccountFacade, Result>(f => f.ApproveListingAsync(member, true, default))).IsSuccess);
        Assert.Equal("Hidden by startup owner", (await OwnerCard()).ListingControls!.Status);
        Assert.DoesNotContain((await Page(Actor.Anonymous)).Team!, c => c.TeamAccountId == id);
        Assert.True((await h.Run<IProfileFacade, Result<TeamMemberProfileDto>>(f => f.GetTeamMemberAsync(Actor.Anonymous, id))).IsFailure);
        Assert.True((await Show(owner, true)).IsSuccess);
        Assert.True((await OwnerCard()).ListingControls!.IsPublic);
        var publicStatus = (await h.Run<IProfileFacade, Result<MyProfileDto>>(f => f.GetMineAsync(member))).Value!.ListingStatus!;
        Assert.True(publicStatus.IsPublic);
        Assert.True(publicStatus.MemberApproved);
        var visible = (await Page(Actor.Anonymous)).Team!.Single(c => c.TeamAccountId == id);
        Assert.Null(visible.ListingControls);
        Assert.True((await h.Run<IProfileFacade, Result<TeamMemberProfileDto>>(f => f.GetTeamMemberAsync(Actor.Anonymous, id))).IsSuccess);
        await h.Run<ITeamAccountFacade, Result>(f => f.ApproveListingAsync(member, false, default));
        await Show(owner, false);
        await Show(owner, true);
        Assert.False((await OwnerCard()).ListingControls!.IsPublic); // A founder cannot manufacture the member's consent.
        Assert.DoesNotContain((await Page(Actor.Anonymous)).Team!, c => c.TeamAccountId == id);
    }

    [Fact]
    public async Task VisibilityOnlyEditsRetainConsentButChangedPublicDetailsNeedFreshApproval()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var member = await h.Team();
        var id = member.TeamAccountId!.Value;
        var original = (await h.Run<ITeamAccountFacade, IReadOnlyList<TeamAccountDto>>(f => f.ListAsync(owner))).Single(t => t.Id == id);
        var request = new CreateTeamAccountRequest(original.FullName, original.Designation, original.Username, original.Email, original.LinkedInUrl,
            GroupMode: original.GroupMode, GroupIds: original.GroupIds.ToArray(), IsCofounder: original.IsCofounder, ShowOnStartupPage: false);
        await h.Run<ITeamAccountFacade, Result>(f => f.ApproveListingAsync(member, true, default));
        Assert.True((await h.Run<ITeamAccountFacade, Result>(f => f.UpdateAsync(owner, id, request))).IsSuccess);
        var hidden = await h.Db(db => db.TeamAccounts.AsNoTracking().SingleAsync(t => t.Id == id));
        Assert.False(hidden.ShowOnStartupPage);
        Assert.NotNull(hidden.ListingApprovedAtUtc);
        Assert.True((await h.Run<ITeamAccountFacade, Result>(f => f.UpdateAsync(owner, id, request with { ShowOnStartupPage = true }))).IsSuccess);
        Assert.True((await h.Run<IProfileFacade, Result<TeamMemberProfileDto>>(f => f.GetTeamMemberAsync(Actor.Anonymous, id))).IsSuccess);
        Assert.True((await h.Run<ITeamAccountFacade, Result>(f => f.UpdateAsync(owner, id, request with { Designation = "Product lead", ShowOnStartupPage = true }))).IsSuccess);
        Assert.Null(await h.Db(db => db.TeamAccounts.Where(t => t.Id == id).Select(t => t.ListingApprovedAtUtc).SingleAsync()));
    }

    [Fact]
    public async Task NewAccountCanStartHiddenAndSqliteUpgradePreservesExistingListings()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var request = new CreateTeamAccountRequest("Mina Rahman", "Product lead", "mina.hidden", "mina@example.org", null, "Demo#2026pass", ShowOnStartupPage: false);
        var created = await h.Run<ITeamAccountFacade, Result<OneTimeCredential>>(f => f.CreateAsync(owner, request));
        Assert.True(created.IsSuccess);
        Assert.False(await h.Db(db => db.TeamAccounts.Where(t => t.Id == created.Value!.TeamAccountId).Select(t => t.ShowOnStartupPage).SingleAsync()));
        // Simulate an existing local database before this column existed.
        await h.Db(async db =>
        {
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE TeamAccounts DROP COLUMN ShowOnStartupPage");
            await db.InitializeDemoDatabaseAsync();
            Assert.True(await db.TeamAccounts.AllAsync(t => t.ShowOnStartupPage));
            await db.Database.ExecuteSqlRawAsync("UPDATE TeamAccounts SET ShowOnStartupPage = 0 WHERE Username = 'mina.hidden'");
            await db.InitializeDemoDatabaseAsync();
            Assert.False(await db.TeamAccounts.Where(t => t.Username == "mina.hidden").Select(t => t.ShowOnStartupPage).SingleAsync());
            return 0;
        });
    }
}

using RiseUp.Entities.Common;
using RiseUp.Facade.Common;
using RiseUp.Facade.Profiles;
using RiseUp.Facade.Startups;
using RiseUp.Facade.TeamAccounts;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public sealed class TeamMemberProfileTests
{
    [Fact]
    public async Task FounderCreatesAccountAndMemberCompletesAndPublishesOwnProfile()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var investor = await h.Investor();
        var request = new CreateTeamAccountRequest("Mina Rahman", "Product lead", "mina.product", "mina@example.org", "https://www.linkedin.com/in/mina", "Demo#2026pass");
        Assert.True((await h.Run<ITeamAccountFacade, Result<OneTimeCredential>>(f => f.CreateAsync(investor, request))).IsFailure);
        var created = await h.Run<ITeamAccountFacade, Result<OneTimeCredential>>(f => f.CreateAsync(owner, request));
        Assert.True(created.IsSuccess);
        var id = created.Value!.TeamAccountId;
        var member = await h.SignIn(request.Username);
        Task<Result<TeamMemberProfileDto>> Read(Actor viewer) => h.Run<IProfileFacade, Result<TeamMemberProfileDto>>(f => f.GetTeamMemberAsync(viewer, id));
        Assert.True((await Read(Actor.Anonymous)).IsFailure);
        Assert.True((await Read(investor)).IsFailure); // A connection to the startup is not consent to a member listing.
        Assert.True((await Read(await h.PendingFounder())).IsFailure);
        Assert.True((await Read(await h.Team())).IsFailure);
        var preview = (await Read(owner)).Value!;
        Assert.False(preview.IsPublic);
        Assert.True(preview.CanManage);
        Assert.False(preview.CanEdit);
        Assert.Equal("Product lead · Nodi Freight", preview.Member.Details!.Headline);
        var professional = (await h.Run<IProfileFacade, Result<ProfessionalProfile>>(f => f.ProfessionalAsync(member, default))).Value!;
        Assert.Equal(request.LinkedInUrl, Assert.Single(professional.Links).Url);
        professional.Bio = "I build tools that make freight easier to manage.";
        professional.Expertise = "Product strategy, Logistics";
        professional.Education = [new School { Institution = "University of Dhaka", Degree = "BBA", Year = 2020 }];
        professional.Experience = [new Job { Company = "Example Logistics", Title = "Product lead", Start = 2021 }];
        Assert.True((await h.Run<IProfileFacade, Result>(f => f.SaveProfessionalAsync(member, professional, default))).IsSuccess);
        Assert.True((await Read(member)).Value!.CanEdit);
        Assert.True((await Read(Actor.Anonymous)).IsFailure);
        Assert.True((await h.Run<ITeamAccountFacade, Result>(f => f.ApproveListingAsync(member, true, default))).IsSuccess);
        var published = (await Read(Actor.Anonymous)).Value!;
        Assert.True(published.IsPublic);
        Assert.False(published.CanEdit);
        Assert.False(published.CanManage);
        Assert.Equal("Mina Rahman", published.Member.Name);
        Assert.Equal("Product lead", published.Member.Role);
        Assert.Equal("BBA", Assert.Single(published.Member.Details!.Education).Degree);
        var startup = (await h.Run<IStartupFacade, Result<StartupDetailDto>>(f => f.GetDetailAsync(Actor.Anonymous, owner.StartupId!.Value, "guest"))).Value!;
        Assert.Contains(startup.Team!, c => c.TeamAccountId == id && c.Name == "Mina Rahman");
        professional.Bio = "Updated by the team member after publication.";
        Assert.True((await h.Run<IProfileFacade, Result>(f => f.SaveProfessionalAsync(member, professional, default))).IsSuccess);
        Assert.Equal(professional.Bio, (await Read(Actor.Anonymous)).Value!.Member.Details!.Bio);
        Assert.True((await h.Run<ITeamAccountFacade, Result>(f => f.ApproveListingAsync(member, false, default))).IsSuccess);
        Assert.Equal(ErrorCodes.NotFound, (await Read(Actor.Anonymous)).Error.Code);
        Assert.Equal(ErrorCodes.NotFound, (await Read(investor)).Error.Code);
    }

    [Theory]
    [InlineData("unapproved")]
    [InlineData("owner-hidden")]
    [InlineData("deactivated")]
    [InlineData("deleted")]
    [InlineData("cofounder-unverified")]
    [InlineData("cofounder-expired")]
    [InlineData("draft")]
    [InlineData("hidden")]
    [InlineData("startup-deleted")]
    [InlineData("startup-suspended")]
    public async Task DirectProfileCannotBypassPublicListingRules(string restriction)
    {
        await using var h = await TestHost.CreateAsync();
        var member = await h.Team();
        var owner = await h.Founder();
        var id = member.TeamAccountId!.Value;
        await h.Run<ITeamAccountFacade, Result>(f => f.ApproveListingAsync(member, true, default));
        Assert.True((await h.Run<IProfileFacade, Result<TeamMemberProfileDto>>(f => f.GetTeamMemberAsync(Actor.Anonymous, id))).IsSuccess);
        await h.Db(async db =>
        {
            var t = (await db.TeamAccounts.FindAsync(id))!;
            var s = (await db.Startups.FindAsync(t.StartupId))!;
            switch (restriction)
            {
                case "owner-hidden": t.ShowOnStartupPage = false; break;
                case "unapproved": t.ListingApprovedAtUtc = null; break;
                case "deactivated": t.Status = TeamAccountStatus.Deactivated; break;
                case "deleted": t.Status = TeamAccountStatus.Deleted; break;
                case "cofounder-unverified": t.IsCofounder = true; t.IdentityVerifiedUntilUtc = null; break;
                case "cofounder-expired": t.IsCofounder = true; t.IdentityVerifiedUntilUtc = h.Clock.UtcNow; break;
                case "draft": s.PublicationStatus = PublicationStatus.Draft; break;
                case "hidden": s.PublicationStatus = PublicationStatus.Hidden; break;
                case "startup-deleted": s.IsDeleted = true; break;
                case "startup-suspended": s.IsSuspended = true; break;
            }
            return await db.SaveChangesAsync();
        });
        var result = await h.Run<IProfileFacade, Result<TeamMemberProfileDto>>(f => f.GetTeamMemberAsync(Actor.Anonymous, id));
        Assert.Equal(ErrorCodes.NotFound, result.Error.Code);
        var startup = await h.Run<IStartupFacade, Result<StartupDetailDto>>(f => f.GetDetailAsync(Actor.Anonymous, owner.StartupId!.Value, "guest"));
        if (startup.IsSuccess) Assert.DoesNotContain(startup.Value!.Team!, c => c.TeamAccountId == id);
        var preview = await h.Run<IProfileFacade, Result<TeamMemberProfileDto>>(f => f.GetTeamMemberAsync(owner, id));
        if (restriction is "deleted" or "startup-deleted" or "startup-suspended") Assert.True(preview.IsFailure);
        else { Assert.True(preview.IsSuccess); Assert.False(preview.Value!.IsPublic); }
    }

    [Fact]
    public async Task CofounderRequiresBothApprovalAndCurrentIdentityVerification()
    {
        await using var h = await TestHost.CreateAsync();
        var member = await h.Team();
        var id = member.TeamAccountId!.Value;
        await h.Db(async db => { var t = (await db.TeamAccounts.FindAsync(id))!; t.IsCofounder = true; t.IdentityVerifiedUntilUtc = h.Clock.UtcNow.AddMinutes(1); return await db.SaveChangesAsync(); });
        Task<Result<TeamMemberProfileDto>> Read() => h.Run<IProfileFacade, Result<TeamMemberProfileDto>>(f => f.GetTeamMemberAsync(Actor.Anonymous, id));
        Assert.True((await Read()).IsFailure);
        await h.Run<ITeamAccountFacade, Result>(f => f.ApproveListingAsync(member, true, default));
        Assert.Equal("Co-founder", (await Read()).Value!.Member.Role);
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(ErrorCodes.NotFound, (await Read()).Error.Code);
    }
}

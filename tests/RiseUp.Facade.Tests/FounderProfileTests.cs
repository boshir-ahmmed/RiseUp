using RiseUp.Facade.Common;
using RiseUp.Facade.Profiles;
using RiseUp.Facade.Startups;
using RiseUp.Entities.Common;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public sealed class FounderProfileTests
{
    [Fact]
    public async Task FounderCardAndPageSharePublicIdentityAndReviewedPortrait()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var id = owner.StartupId!.Value;
        await h.Db(async db => { var p = db.MemberProfiles.Single(p => p.AccountId == owner.AccountId); p.ReviewedPortraitId = null; return await db.SaveChangesAsync(); });
        var details = new ProfessionalProfile { Headline = "Founder building freight tools", Bio = "A public professional biography.",
            Education = [new School { Institution = "Dhaka University", Degree = "BBA", Year = 2014 }] };
        Assert.True((await h.Run<IProfileFacade, Result>(f => f.SaveProfessionalAsync(owner, details, default))).IsSuccess);
        Task<Result<FounderProfileDto>> Read(Actor viewer) => h.Run<IProfileFacade, Result<FounderProfileDto>>(f => f.GetFounderAsync(viewer, id));
        var guest = (await Read(Actor.Anonymous)).Value!;
        Assert.Equal("Founder", guest.Founder.Name);
        Assert.Null(guest.Founder.Photo); // An unreviewed portrait must not appear publicly.
        Assert.Equal(id, guest.Founder.FounderStartupId);
        Assert.False(guest.CanEdit);
        Assert.True(guest.IsPublic);
        Assert.Equal("BBA", guest.Founder.Details!.Education.Single().Degree);
        Assert.True((await Read(owner)).Value!.CanEdit);
        await h.Run<IProfileFacade, Result>(f => f.SetPublicNameAsync(owner, "Farhan"));
        await h.Db(async db => { var p = db.MemberProfiles.Single(p => p.AccountId == owner.AccountId); p.ReviewedPortraitId = p.PhotoMediaId; return await db.SaveChangesAsync(); });
        var publicProfile = (await Read(await h.Investor())).Value!;
        Assert.Equal("Farhan", publicProfile.Founder.Name);
        Assert.NotNull(publicProfile.Founder.Photo);
        var startup = (await h.Run<IStartupFacade, Result<StartupDetailDto>>(f => f.GetDetailAsync(Actor.Anonymous, id, "guest"))).Value!;
        var card = startup.Team!.Single(c => c.FounderStartupId == id);
        Assert.Equal(publicProfile.Founder.Name, card.Name);
        Assert.Equal(publicProfile.Founder.Photo, card.Photo);
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("hidden")]
    [InlineData("startup-deleted")]
    [InlineData("startup-suspended")]
    [InlineData("founder-deleted")]
    [InlineData("founder-suspended")]
    public async Task FounderPageHonorsPublicationAndAccountStatus(string restriction)
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        await h.Db(async db =>
        {
            var s = (await db.Startups.FindAsync(owner.StartupId))!;
            var u = (await db.UserAccounts.FindAsync(owner.AccountId))!;
            switch (restriction)
            {
                case "draft": s.PublicationStatus = PublicationStatus.Draft; break;
                case "hidden": s.PublicationStatus = PublicationStatus.Hidden; break;
                case "startup-deleted": s.IsDeleted = true; break;
                case "startup-suspended": s.IsSuspended = true; break;
                case "founder-deleted": u.DeletedAtUtc = h.Clock.UtcNow; break;
                case "founder-suspended": u.IsSuspended = true; break;
            }
            return await db.SaveChangesAsync();
        });
        var publicPage = await h.Run<IProfileFacade, Result<FounderProfileDto>>(f => f.GetFounderAsync(Actor.Anonymous, owner.StartupId!.Value));
        Assert.Equal(ErrorCodes.NotFound, publicPage.Error.Code);
        var preview = await h.Run<IProfileFacade, Result<FounderProfileDto>>(f => f.GetFounderAsync(owner, owner.StartupId!.Value));
        if (restriction is "draft" or "hidden") { Assert.True(preview.IsSuccess); Assert.False(preview.Value!.IsPublic); }
        else Assert.True(preview.IsFailure);
    }
}

using Microsoft.Extensions.DependencyInjection;
using RiseUp.Entities.Abstractions;
using RiseUp.Facade.Common;
using RiseUp.Facade.Profiles;
using RiseUp.Facade.Startups;
using RiseUp.Facade.TeamAccounts;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public sealed class ProfessionalProfileTests
{
    [Fact]
    public async Task TeamEditsOwnCardAndFounderRetainsControlOfRoleAndContact()
    {
        await using var h = await TestHost.CreateAsync();
        var team = await h.Team();
        var founder = await h.Founder();
        var investor = await h.Investor();
        var card = new ProfessionalProfile { Headline = "Product lead", City = "Khulna", Expertise = "Retail, Analytics",
            Education = [new School { Institution = "University of Dhaka", Degree = "BBA", Year = 2018 }],
            Experience = [new Job { Company = "Demo Retail", Title = "CEO", Start = 2020, Founded = true, Outcome = "Running" }],
            Links = [new ProfileLink { Platform = "LinkedIn", Url = "https://www.linkedin.com/in/example" }] };
        Task<Result> Save(Actor a) => h.Run<IProfileFacade, Result>(p => p.SaveProfessionalAsync(a, card, default));
        Assert.True((await Save(team)).IsSuccess);
        card.FounderRole = "CEO";
        Assert.True((await Save(team)).IsFailure);
        Assert.True((await Save(investor)).IsFailure);
        Assert.True((await Save(founder)).IsSuccess);
        var beforeConsent = await h.Run<IStartupFacade, Result<StartupDetailDto>>(s => s.GetDetailAsync(Actor.Anonymous, founder.StartupId!.Value, "guest"));
        Assert.DoesNotContain(beforeConsent.Value!.Team!, c => c.Name == team.Name);
        Assert.True((await h.Run<ITeamAccountFacade, Result>(t => t.ApproveListingAsync(team, true, default))).IsSuccess);
        var startup = await h.Run<IStartupFacade, Result<StartupDetailDto>>(s => s.GetDetailAsync(Actor.Anonymous, founder.StartupId!.Value, "guest"));
        Assert.Null(startup.Value!.ContactPhone);
        Assert.Null(startup.Value.ContactEmail);
        Assert.Contains(startup.Value.Team!, c => c.Role == "CEO" && c.Name == "Founder");
        Assert.Contains(startup.Value.Team!, c => c.Name == team.Name && c.Details!.Education.Single().Degree == "BBA" && c.Role != "CEO");
        card.Links[0].Url = "javascript:void(0)";
        Assert.True((await Save(founder)).IsFailure);
    }

    private sealed class Sms : IPhoneVerification
    {
        public bool Enabled => true;
        public Task<string?> StartAsync(string number, CancellationToken ct) => Task.FromResult<string?>("challenge");
        public Task<bool> CheckAsync(string challenge, string code, CancellationToken ct) => Task.FromResult(challenge == "challenge" && code == "123456");
    }

    [Fact]
    public async Task NumberChangesOnlyAfterApprovalAndCannotBeVerifiedTwice()
    {
        await using var h = await TestHost.CreateAsync(configure: s => s.AddSingleton<IPhoneVerification>(new Sms()));
        var f = await h.Founder();
        Task<Result> Check(string code) => h.Run<IProfileFacade, Result>(p => p.ConfirmCodeAsync(f, code, default));
        Task<Result<PhoneStatus>> Status() => h.Run<IProfileFacade, Result<PhoneStatus>>(p => p.PhoneAsync(f, default));
        var original = (await Status()).Value!.Number;
        Assert.True((await h.Run<IProfileFacade, Result>(p => p.RequestCodeAsync(f, "01744499117", default))).IsSuccess);
        Assert.True((await h.Run<IProfileFacade, Result>(p => p.RequestCodeAsync(f, "01744499117", default))).IsFailure);
        Assert.True((await Check("000000")).IsFailure);
        Assert.Equal(original, (await Status()).Value!.Number);
        Assert.True((await Check("123456")).IsSuccess);
        var status = (await Status()).Value!;
        Assert.True(status.Verified);
        Assert.Equal("+8801744499117", status.Number);
        Assert.True((await Check("123456")).IsFailure);
    }
}

using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RiseUp.DataAccess;
using RiseUp.DataAccess.Seed;

namespace RiseUp.Web.SmokeTests;

public sealed class TeamMemberPageTests(RiseUpFactory factory) : IClassFixture<RiseUpFactory>
{
    [Fact]
    public async Task FounderCardOpensPublicProfessionalPageWithoutLegalNameOrContact()
    {
        using var guest = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        Assert.Contains("href=\"/founders/1\"", await guest.GetStringAsync("/startups/1"));
        using var response = await guest.GetAsync("/founders/1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("<h1>Founder</h1>", html);
        Assert.Contains("Work and startup experience", html);
        Assert.DoesNotContain("Farhan Kabir", html);
        Assert.DoesNotContain("farhan@nodifreight.example", html);
        Assert.DoesNotContain("Edit my profile", html);
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync("/founders/2147483647")).StatusCode);
    }

    [Fact]
    public async Task MemberPageUsesConsentGateAndDoesNotExposeAccountContacts()
    {
        using var guest = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        int id;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
            var member = await db.TeamAccounts.SingleAsync(t => t.Username == "rafi.ops");
            id = member.Id;
            member.ListingApprovedAtUtc = null;
            await db.SaveChangesAsync();
        }
        var url = $"/team-members/{id}";
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync("/team-members/2147483647")).StatusCode);
        using var self = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        var login = await self.GetStringAsync("/login");
        var token = Regex.Match(login, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        await self.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Identifier"] = "rafi.ops", ["Password"] = DemoDataSeeder.DemoPassword, ["__RequestVerificationToken"] = token
        }));
        using var preview = await self.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.True(preview.Headers.CacheControl?.NoStore);
        var previewHtml = await preview.Content.ReadAsStringAsync();
        Assert.Contains("Private preview", previewHtml);
        Assert.Contains("Edit my profile", previewHtml);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
            (await db.TeamAccounts.FindAsync(id))!.ListingApprovedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        using var published = await guest.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        Assert.True(published.Headers.CacheControl?.NoStore);
        var html = await published.Content.ReadAsStringAsync();
        Assert.Contains("<h1>Rafi Ahmed</h1>", html);
        Assert.Contains("Work and startup experience", html);
        Assert.DoesNotContain("Private preview", html);
        Assert.DoesNotContain("Edit my profile", html);
        Assert.DoesNotContain("rafi.ops", html);
        Assert.DoesNotContain("rafi@nodifreight.example", html);
        Assert.Contains($"href=\"{url}\"", await guest.GetStringAsync("/startups/1"));
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
            (await db.TeamAccounts.FindAsync(id))!.ListingApprovedAtUtc = null;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync(url)).StatusCode);
        Assert.DoesNotContain($"href=\"{url}\"", await guest.GetStringAsync("/startups/1"));
    }
}

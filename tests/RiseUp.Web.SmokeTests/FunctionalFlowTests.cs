using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using RiseUp.DataAccess;
using RiseUp.Entities.Common;

namespace RiseUp.Web.SmokeTests;

public class FunctionalFlowTests(RiseUpFactory factory) : IClassFixture<RiseUpFactory>
{
    private static string Token(string html) => Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
    private async Task<HttpClient> Login(string email)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        var html = await client.GetStringAsync("/login");
        var signedIn = await client.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string, string> { ["Identifier"] = email, ["Password"] = "Demo#2026pass", ["__RequestVerificationToken"] = Token(html) }));
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        return client;
    }

    [Fact]
    public async Task InvalidAskRetainsSubmittedAmountsAndCategoriesWithoutChangingSavedPackage()
    {
        using var client = await Login("farhan@nodifreight.example");
        var html = await client.GetStringAsync("/pitches");
        var response = await client.PostAsync("/pitches/package/ask", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(html), ["amountBdt"] = "7000000", ["instrument"] = "Equity",
            ["valuationBdt"] = "35000000", ["discountPercent"] = "0", ["runwayMonths"] = "18", ["minTicketBdt"] = "500000",
            ["fundLabels"] = "Original hiring plan", ["fundPercents"] = "60"
        }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var invalid = await response.Content.ReadAsStringAsync();
        Assert.Contains("value=\"7000000\"", invalid);
        Assert.Contains("value=\"Original hiring plan\"", invalid);
        Assert.Contains("value=\"60\"", invalid);
        Assert.Contains("100%", invalid);
        Assert.DoesNotContain("<code>validation", invalid);
        Assert.DoesNotContain("Original hiring plan", await client.GetStringAsync("/pitches"));
    }

    [Theory]
    [InlineData("/requests/")]
    [InlineData("/pitch-room/")]
    public async Task AcceptRedirectsToThatRequestsConversation(string route)
    {
        // Each case uses a fresh pending request for a different investor, while the founder already has a chat.
        var email = route == "/requests/" ? "imran@angel.example" : "tanvir@deltagp.example";
        using var client = await Login(email);
        int id;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
            var investor = await db.InvestorProfiles.SingleAsync(i => i.AccountId == db.UserAccounts.Where(a => a.Email == email).Select(a => a.Id).Single());
            var request = new RiseUp.Entities.Connections.ConnectionRequest { StartupId = 1, InvestorId = investor.Id, Type = RequestType.Pitch, Status = RequestStatus.Pending, Message = "Test request with its own conversation.", IdempotencyKey = Guid.NewGuid().ToString(), SentAtUtc = DateTime.UtcNow, ExpiresAtUtc = DateTime.UtcNow.AddDays(14) };
            db.ConnectionRequests.Add(request); await db.SaveChangesAsync(); id = request.Id;
        }
        var page = await client.GetStringAsync("/requests");
        var response = await client.PostAsync(route + id + "/respond", new FormUrlEncodedContent(new Dictionary<string, string> { ["accept"] = "true", ["__RequestVerificationToken"] = Token(page) }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        Assert.Matches(@"^/conversations/\d+$", location);
        using var check = factory.Services.CreateScope();
        var dbCheck = check.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        var req = await dbCheck.ConnectionRequests.FindAsync(id);
        var connection = await dbCheck.Connections.SingleAsync(c => c.StartupId == req!.StartupId && c.InvestorId == req.InvestorId);
        Assert.Equal($"/conversations/{connection.ConversationId}", location);
    }

    [Fact]
    public async Task StudioSeparatesPackageSuggestionsFromDeliveryAndRetainsAnInvalidDraft()
    {
        using var client = await Login("farhan@nodifreight.example");
        var html = await client.GetStringAsync("/pitches");
        Assert.Contains("Package sections", html);
        Assert.Contains("id=\"allocation\"", html);
        var send = await client.GetStringAsync("/pitches?tab=send");
        Assert.Contains("data-review-pitch", send);
        var note = new string('x', 3001);
        var response = await client.PostAsync("/pitches/draft", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(send), ["text"] = note
        }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(note, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TeamMemberGetsSeparateEvidenceSlotsAndNoSaveButton()
    {
        using var client = await Login("rafi.ops");
        Assert.DoesNotContain("data-save=", await client.GetStringAsync("/"));
        var evidence = await client.GetStringAsync("/profile-evidence");
        Assert.Contains("Government ID", evidence);
        Assert.Contains("Submit selfie", evidence);
    }

    [Fact]
    public async Task UnapprovedAffiliationKeepsPitchContextThroughEvidence()
    {
        const string email = "sadia@padmavc.example";
        using var client = await Login(email);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        var investor = await db.InvestorProfiles.SingleAsync(i => i.AccountId == db.UserAccounts.Where(a => a.Email == email).Select(a => a.Id).Single());
        var original = investor.AffiliationVerified;
        var pending = new RiseUp.Entities.Connections.ConnectionRequest { StartupId = 1, InvestorId = investor.Id,
            Type = RequestType.Pitch, Status = RequestStatus.Pending, Message = "Review affiliation",
            IdempotencyKey = Guid.NewGuid().ToString(), SentAtUtc = DateTime.UtcNow, ExpiresAtUtc = DateTime.UtcNow.AddDays(14) };
        db.ConnectionRequests.Add(pending);
        investor.AffiliationVerified = false;
        await db.SaveChangesAsync();
        try
        {
            var checks = $"/verification?pitch={pending.Id}";
            var evidence = $"/profile-evidence?pitch={pending.Id}";
            Assert.Contains(checks, await client.GetStringAsync("/requests"));
            Assert.Contains(evidence, await client.GetStringAsync(checks));
            Assert.Contains($"/pitch-room/{pending.Id}", await client.GetStringAsync(evidence));
        }
        finally
        {
            investor.AffiliationVerified = original;
            db.ConnectionRequests.Remove(pending);
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task StartupLocationFilterMatchesCityAndOffersClear()
    {
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync("/startups?Text=Nodi&Location=Dhak");
        Assert.Contains("name=\"Location\" value=\"Dhak\"", html);
        Assert.Contains(">Nodi Freight</a>", html);
        Assert.Contains("href=\"/startups\">Clear", html);
        Assert.Contains("No startups match", await client.GetStringAsync("/startups?Location=%25"));
    }

    [Theory]
    [InlineData("farhan@nodifreight.example", "/pitches?tab=send", "/shortlist")]
    [InlineData("sadia@padmavc.example", "/settings#investment-preferences", "/wallet")]
    [InlineData("rafi.ops", "/profile-evidence", "/requests")]
    public async Task DirectoryShowsOnlyApplicableTools(string email, string expected, string excluded)
    {
        using var client = await Login(email);
        var tools = await client.GetStringAsync("/tools");
        Assert.Contains($"href=\"{expected}\"", tools);
        Assert.Contains("href=\"/conversations?archived=true\"", tools);
        Assert.DoesNotContain($"href=\"{excluded}\"", tools);
        Assert.DoesNotContain("href=\"/admin", tools);
    }

    private static Task<HttpResponseMessage> Submit(HttpClient client, string path, string page, Dictionary<string,string> fields)
    {
        fields["__RequestVerificationToken"] = Token(page);
        return client.PostAsync(path, new FormUrlEncodedContent(fields));
    }

    [Fact]
    public async Task ArchiveAffectsOnlyThisMemberAndCanBeReversed()
    {
        using var founder = await Login("farhan@nodifreight.example");
        using var investor = await Login("sadia@padmavc.example");
        var page = await founder.GetStringAsync("/conversations/1");
        Assert.Contains("href=\"#meetings\"", page);
        Assert.Contains("href=\"/conversations/1\">Message", await investor.GetStringAsync("/startups/1"));
        var path = "/conversations/1/archive";
        var moved = await Submit(founder, path, page, new() { ["archived"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, moved.StatusCode);
        try
        {
            Assert.Contains("Move to inbox", await founder.GetStringAsync("/conversations?archived=true"));
            Assert.DoesNotContain("data-chat-id=\"1\"", await founder.GetStringAsync("/conversations"));
            Assert.Contains("data-chat-id=\"1\"", await investor.GetStringAsync("/conversations"));
            Assert.DoesNotContain("Move to inbox", await investor.GetStringAsync("/conversations/1"));
        }
        finally
        {
            await Submit(founder, path, page, new() { ["archived"] = "false" });
        }
        Assert.Contains("Archive chat", await founder.GetStringAsync("/conversations/1"));
    }

    [Fact]
    public async Task PendingFounderCanSaveButMustVerifyBeforeReacting()
    {
        using var client = await Login("ayesha@krishicloud.example");
        var feed = await client.GetStringAsync("/");
        Assert.DoesNotContain("data-like=", feed);
        Assert.Contains("data-save=", feed);
        Assert.Contains("data-save=", await client.GetStringAsync("/posts/1"));
        var settings = await client.GetStringAsync("/settings");
        Assert.Contains("name=\"BusinessModel\" rows=", settings);
        Assert.Contains("name=\"Tags\" maxlength=\"300\"", settings);
    }

    private async Task<HttpClient> LoginAdmin(string role)
    {
        var client = await Login($"{role}@riseup.example");
        var page = await client.GetStringAsync("/account/mfa");
        var response = await Submit(client, "/account/mfa", page, new() { ["Code"] = "123456" });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return client;
    }

    [Fact]
    public async Task ModeratorNeedsConfirmedMatchingReportAndFreshAccountState()
    {
        using var client = await LoginAdmin("moderator");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        var report = new RiseUp.Entities.Governance.UserReport
        {
            TargetReference = "startup:3", Kind = ReportKind.Profile, ReporterAccountId = 1,
            Reason = "Test moderator workflow", Status = ReportStatus.Open
        };
        db.Reports.Add(report);
        await db.SaveChangesAsync();
        var page = await client.GetStringAsync("/admin/reports");
        Assert.Contains("/admin/startups/3/suspend", page);
        var fields = new Dictionary<string,string> { ["suspend"] = "true", ["reason"] = "Review evidence", ["reportId"] = report.Id.ToString() };
        Task<bool> Suspended(int id) => db.Startups.AsNoTracking().AnyAsync(s => s.Id == id && s.IsSuspended);
        await Submit(client, "/admin/startups/3/suspend", page, fields);
        Assert.False(await Suspended(3));
        fields["confirmed"] = "true";
        await Submit(client, "/admin/startups/2/suspend", page, fields);
        Assert.False(await Suspended(2));
        try
        {
            await Submit(client, "/admin/startups/3/suspend", page, fields);
            Assert.True(await Suspended(3));
            Assert.Contains("Restore startup", await client.GetStringAsync("/admin/reports"));
            await Submit(client, "/admin/startups/3/suspend", page, fields);
            Assert.Contains("Review the latest account", await client.GetStringAsync("/admin/reports"));
        }
        finally
        {
            fields["suspend"] = "false";
            await Submit(client, "/admin/startups/3/suspend", page, fields);
            db.Reports.Remove(report);
            await db.SaveChangesAsync();
        }
        Assert.False(await Suspended(3));
    }

    [Fact]
    public async Task ExpiryRequiresConfirmationAndAnActiveApplication()
    {
        using var client = await LoginAdmin("verify");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        var startup = await db.Startups.SingleAsync(s => s.Id == 4);
        var app = new RiseUp.Entities.Verification.VerificationApplication
        {
            StartupId = startup.Id, Subject = VerificationSubject.Startup,
            SubmittedAtUtc = DateTime.UtcNow, Status = VerificationStatus.Verified
        };
        db.VerificationApplications.Add(app);
        await db.SaveChangesAsync();
        var page = await client.GetStringAsync("/admin/verification");
        var fields = new Dictionary<string,string> { ["applicationId"] = app.Id.ToString(), ["reason"] = "Expired evidence" };
        const string path = "/admin/verification/expire";
        try
        {
            Assert.Contains(path, page);
            await Submit(client, path, page, fields);
            Assert.Contains(path, await client.GetStringAsync("/admin/verification"));
            fields["confirmed"] = "true";
            await Submit(client, path, page, fields);
            await db.Entry(startup).ReloadAsync();
            Assert.Equal(VerificationStatus.Expired, startup.VerificationStatus);
            Assert.DoesNotContain(path, await client.GetStringAsync("/admin/verification"));
        }
        finally
        {
            await db.Entry(startup).ReloadAsync();
            startup.VerificationStatus = VerificationStatus.Verified;
            db.VerificationApplications.Remove(app);
            await db.SaveChangesAsync();
        }
    }
}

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
}

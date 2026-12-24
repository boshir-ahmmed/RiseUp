using System.Net;
using System.Text.RegularExpressions;
using RiseUp.DataAccess.Seed;

namespace RiseUp.Web.SmokeTests;

public sealed class AccountLifecycleWebTests(RiseUpFactory factory) : IClassFixture<RiseUpFactory>
{
    private HttpClient Browser() => factory.CreateClient(new()
    {
        BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
    });

    private static async Task<HttpResponseMessage> Post(HttpClient client, string page, string action, Dictionary<string, string> fields)
    {
        var html = await client.GetStringAsync(page);
        Assert.Contains($"action=\"{action}\"", html);
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);
        fields["__RequestVerificationToken"] = token;
        return await client.PostAsync(action, new FormUrlEncodedContent(fields));
    }

    private static Task<HttpResponseMessage> Login(HttpClient client, string email, string password = DemoDataSeeder.DemoPassword) =>
        Post(client, "/login", "/login", new() { ["Identifier"] = email, ["Password"] = password });

    private static string Link(string page, string path)
    {
        var match = Regex.Match(page, $@"href=""({path}\?token=[^""]+)""");
        Assert.True(match.Success, $"Missing development link for {path}.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    [Theory]
    [InlineData("founder", "01712345678")]
    [InlineData("investor", "01712345679")]
    public async Task RegisterResendVerifyRecoverAndSignInAgain(string role, string phone)
    {
        using var client = Browser();
        var email = role + "@account-journey.example";
        using var registration = await Post(client, "/register/" + role, "/register", new()
        {
            ["Role"] = role, ["FullName"] = "Account Tester", ["Phone"] = phone, ["Email"] = email,
            ["Password"] = DemoDataSeeder.DemoPassword, ["AcceptTerms"] = "true", ["StartupName"] = "Route Studio"
        });
        var first = Link(await registration.Content.ReadAsStringAsync(), "/account/verify-email");
        using var pending = await Login(client, email);
        Assert.Contains("Please verify your email", await pending.Content.ReadAsStringAsync());
        using var resend = await Post(client, "/login", "/account/resend-verification", new() { ["email"] = email });
        Assert.Equal(HttpStatusCode.Redirect, resend.StatusCode);
        var second = Link(await client.GetStringAsync("/login"), "/account/verify-email");
        Assert.NotEqual(first, second);
        using var verified = await client.GetAsync(second);
        Assert.Contains("Email verified", await client.GetStringAsync("/login"));
        using var stale = await client.GetAsync(first);
        Assert.Contains("invalid or has expired", await client.GetStringAsync("/login"));
        using var login = await Login(client, email);
        Assert.Equal("/dashboard", login.Headers.Location?.ToString());
        using var recovery = Browser();
        const string forgot = "/account/forgot-password";
        using var forgotPost = await Post(recovery, forgot, forgot, new() { ["email"] = email });
        var reset = Link(await recovery.GetStringAsync(forgot), "/account/reset-password");
        const string password = "ChangedPass123";
        using var changed = await Post(recovery, reset, "/account/reset-password",
            new() { ["token"] = new Uri(recovery.BaseAddress!, reset).Query["?token=".Length..], ["password"] = password });
        Assert.Equal("/login", changed.Headers.Location?.ToString());
        using var oldSession = await client.GetAsync("/dashboard");
        Assert.Contains("/login", oldSession.Headers.Location?.ToString());
        using var newSession = await Login(recovery, email, password);
        Assert.Equal("/dashboard", newSession.Headers.Location?.ToString());
    }

    [Fact]
    public async Task IncorrectDeletionConfirmationReturnsToSettingsWithoutLosingTheSession()
    {
        using var client = Browser();
        using var login = await Login(client, "imran@angel.example");
        using var rejected = await Post(client, "/settings", "/account/delete", new() { ["confirmation"] = "delete" });
        Assert.Equal("/settings", rejected.Headers.Location?.ToString());
        Assert.Contains("Type DELETE to confirm.", await client.GetStringAsync("/settings"));
    }
}

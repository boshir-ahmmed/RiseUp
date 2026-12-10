using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RiseUp.DataAccess.Seed;
using RiseUp.Web.UI.Infrastructure;

namespace RiseUp.Web.SmokeTests;

public class AuditWebTests(RiseUpFactory factory) : IClassFixture<RiseUpFactory>
{
    private static async Task<HttpResponseMessage> Post(HttpClient client, string page, string target, Dictionary<string, string> fields)
    {
        var html = await client.GetStringAsync(page);
        fields["__RequestVerificationToken"] = Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        return await client.PostAsync(target, new FormUrlEncodedContent(fields));
    }
    private static Task<HttpResponseMessage> Login(HttpClient client, string identifier) => Post(client, "/login", "/login",
        new() { ["Identifier"] = identifier, ["Password"] = DemoDataSeeder.DemoPassword });
    private HttpClient Client() => factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    [Fact]
    public async Task BrowsingAccountPagesDoesNotConsumeAuthenticationBudget()
    {
        using var limited = factory.WithWebHostBuilder(b => b.UseSetting("RateLimits:AuthPerMinute", "1"));
        using var client = limited.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/login")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/account/access-denied")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Redirect, (await Login(client, "imran@angel.example")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(client, "imran@angel.example")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/login")).StatusCode);
    }

    [Fact]
    public async Task PasswordChangeInvalidatesOtherBrowserAndKeepsPublicNamePrivate()
    {
        using var one = Client();
        using var two = Client();
        Assert.Equal(HttpStatusCode.Redirect, (await Login(one, "farhan@nodifreight.example")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await Login(two, "farhan@nodifreight.example")).StatusCode);
        Assert.Contains("Good to see you, Farhan", await one.GetStringAsync("/dashboard"));
        using var guest = Client();
        Assert.DoesNotContain("Farhan", await guest.GetStringAsync("/founders/1"));
        var changed = await Post(one, "/account/change-password", "/account/change-password", new()
        { ["currentPassword"] = DemoDataSeeder.DemoPassword, ["newPassword"] = "Changed#2026pass", ["confirmPassword"] = "Changed#2026pass" });
        Assert.Equal(HttpStatusCode.Redirect, changed.StatusCode);
        var stale = await two.GetAsync("/dashboard");
        Assert.Equal(HttpStatusCode.Redirect, stale.StatusCode);
        Assert.Contains("/login", stale.Headers.Location!.ToString());
    }

    [Fact]
    public async Task ForeignAndMissingPitchRoomsHaveTheSameStatus()
    {
        using var client = Client();
        await Login(client, "imran@angel.example");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/pitch-room/1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/pitch-room/999999")).StatusCode);
    }

    [Theory]
    [InlineData("10.0.0.10", "203.0.113.7", "https")]
    [InlineData("10.0.0.11", "10.0.0.11", "http")]
    public async Task OnlyConfiguredProxyCanSupplyClientAddressAndScheme(string source, string expectedAddress, string expectedScheme)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Configuration["ForwardedHeaders:KnownProxies:0"] = "10.0.0.10";
        DeploymentSecurity.Configure(builder);
        using var services = builder.Services.BuildServiceProvider();
        var context = new DefaultHttpContext();
        context.Request.Scheme = "http";
        context.Connection.RemoteIpAddress = IPAddress.Parse(source);
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.7";
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        var middleware = new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance,
            services.GetRequiredService<IOptions<ForwardedHeadersOptions>>());
        await middleware.Invoke(context);
        Assert.Equal(expectedAddress, context.Connection.RemoteIpAddress!.ToString());
        Assert.Equal(expectedScheme, context.Request.Scheme);
    }

    [Fact]
    public void PersistentKeysSurviveNewHostAndAreRequiredOutsideDevelopment()
    {
        var path = Path.Combine(Path.GetTempPath(), "riseup-keys-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
            Assert.Throws<InvalidOperationException>(() => DeploymentSecurity.Configure(builder));
            builder.Configuration["DataProtection:KeyPath"] = path;
            DeploymentSecurity.Configure(builder);
            string value;
            using (var first = builder.Services.BuildServiceProvider())
                value = first.GetRequiredService<IDataProtectionProvider>().CreateProtector("restart-test").Protect("private-cookie");
            var restart = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
            restart.Configuration["DataProtection:KeyPath"] = path;
            DeploymentSecurity.Configure(restart);
            using var second = restart.Services.BuildServiceProvider();
            Assert.Equal("private-cookie", second.GetRequiredService<IDataProtectionProvider>().CreateProtector("restart-test").Unprotect(value));
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }
}

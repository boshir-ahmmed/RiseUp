using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using RiseUp.DataAccess.Seed;

namespace RiseUp.Web.SmokeTests;

public sealed class ProfileEditorTests(RiseUpFactory factory) : IClassFixture<RiseUpFactory>
{
    private static string Token(string html) => Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;

    private async Task<HttpClient> SignIn(string identifier)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        var login = await client.GetStringAsync("/login");
        using var response = await client.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Identifier"] = identifier, ["Password"] = DemoDataSeeder.DemoPassword, ["__RequestVerificationToken"] = Token(login)
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return client;
    }

    [Theory]
    [InlineData("farhan@nodifreight.example", true, true)]
    [InlineData("rafi.ops", true, false)]
    [InlineData("sadia@padmavc.example", false, false)]
    public async Task UnifiedEditorKeepsRoleSpecificFieldsAndLegacyAccess(string identifier, bool professional, bool founder)
    {
        using var client = await SignIn(identifier);
        var html = await client.GetStringAsync("/me/edit");
        Assert.Contains("data-profile-editor", html);
        Assert.Contains("data-profile-step=\"photos\"", html);
        Assert.Equal(professional, html.Contains("data-profile-step=\"education\"", StringComparison.Ordinal));
        Assert.Equal(founder, html.Contains("name=\"FounderRole\"", StringComparison.Ordinal));
        Assert.Equal(founder, html.Contains("action=\"/me/legal-name\"", StringComparison.Ordinal));
        if (identifier == "rafi.ops")
        {
            Assert.Contains("action=\"/team/listing-consent\"", html);
            Assert.DoesNotContain("name=\"Name\"", html);
        }
        using var oldPage = await client.GetAsync("/me/professional");
        if (professional) Assert.Equal("/me/edit#about", oldPage.Headers.Location?.OriginalString);
        else Assert.Contains("access-denied", oldPage.Headers.Location?.OriginalString ?? "");
    }

    [Fact]
    public async Task InvalidProfessionalSubmissionKeepsAllStepsAndRowsThenSavesInPlace()
    {
        using var client = await SignIn("farhan@nodifreight.example");
        var html = await client.GetStringAsync("/me/edit");
        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(html), ["returnStep"] = "experience",
            ["Headline"] = "Building a better freight service", ["City"] = "Dhaka", ["Bio"] = "My edited biography",
            ["Education.Index"] = "new0", ["Education[new0].Institution"] = "Dhaka University", ["Education[new0].Year"] = "2020",
            ["Experience.Index"] = "new1", ["Experience[new1].Company"] = "Example Logistics",
            ["Experience[new1].Title"] = "Operations lead", ["Experience[new1].Start"] = "2022", ["Experience[new1].End"] = "2020"
        };
        using var invalid = await client.PostAsync("/me/professional", new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        var rejected = await invalid.Content.ReadAsStringAsync();
        Assert.Contains("data-initial-step=\"experience\"", rejected);
        Assert.Contains("Each job needs an organization", rejected);
        Assert.Contains("value=\"Building a better freight service\"", rejected);
        Assert.Contains("value=\"Dhaka University\"", rejected);
        Assert.Contains("name=\"Experience[new1].Title\" value=\"Operations lead\"", rejected);
        Assert.Contains("data-profile-step=\"photos\"", rejected);
        Assert.DoesNotContain("Building a better freight service", await client.GetStringAsync("/me/edit"));

        fields["Experience[new1].End"] = "2024";
        fields["Education[new0].Year"] = "999999999999"; // A binding error must not erase the entered value.
        using var badYear = await client.PostAsync("/me/professional", new FormUrlEncodedContent(fields));
        Assert.Contains("value=\"999999999999\"", await badYear.Content.ReadAsStringAsync());

        fields["Education[new0].Year"] = "2020";
        using var saved = await client.PostAsync("/me/professional", new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.Equal("/me/edit#experience", saved.Headers.Location?.OriginalString);
        var persisted = await client.GetStringAsync("/me/edit");
        Assert.Contains("value=\"Building a better freight service\"", persisted);
        Assert.Contains("value=\"Operations lead\"", persisted);
        Assert.Contains("value=\"Dhaka University\"", persisted);
    }
}

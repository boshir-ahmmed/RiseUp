using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RiseUp.DataAccess;
using RiseUp.DataAccess.Seed;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;

namespace RiseUp.Web.SmokeTests;

/// <summary>Each journey gets a fresh demo database. All business changes go through MVC forms.</summary>
public sealed class CrossRoleJourneyTests : IAsyncDisposable
{
    private readonly RiseUpFactory factory = new();
    private const string Founder = "farhan@nodifreight.example";
    private const string Investor = "sadia@padmavc.example";

    public ValueTask DisposeAsync() => factory.DisposeAsync();

    private HttpClient Browser() => factory.CreateClient(new()
    {
        BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
    });

    private async Task<HttpClient> Login(string email, string password = DemoDataSeeder.DemoPassword)
    {
        var browser = Browser();
        var next = await Submit(browser, await browser.GetStringAsync("/login"), "/login",
            new() { ["Identifier"] = email, ["Password"] = password });
        if (next.StartsWith("/account/mfa", StringComparison.Ordinal))
        {
            // The development adapter accepts six digits for seeded administrators only.
            await Submit(browser, await browser.GetStringAsync(next), "/account/mfa", new() { ["Code"] = "123456" });
        }
        return browser;
    }

    private static string Capture(string html, string pattern)
    {
        var match = Regex.Match(html, pattern);
        Assert.True(match.Success, $"Expected a rendered control matching {pattern}.");
        return match.Groups[1].Value;
    }

    private static string Hidden(string html, string name) =>
        Capture(html, $@"name=""{name}""[^>]*value=""([^""]+)""");

    private static async Task<string> Submit(HttpClient browser, string html, string action, Dictionary<string, string> fields)
    {
        Assert.Contains($"action=\"{action}\"", html);
        fields["__RequestVerificationToken"] = Hidden(html, "__RequestVerificationToken");
        using var response = await browser.PostAsync(action, new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return response.Headers.Location!.ToString();
    }

    private async Task<int> Balance()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        return await db.Wallets.Where(w => w.StartupId == 1).Select(w => w.WelcomeBalance + w.PurchasedBalance).SingleAsync();
    }

    private sealed class SimulatedWriter : IGuideWriter
    {
        internal readonly List<GuideQuestion> Asked = [];
        public Task<WrittenGuide?> WriteAsync(GuideQuestion question, CancellationToken ct)
        {
            Asked.Add(question);
            return Task.FromResult(question.Question.Contains("fail") ? null : new WrittenGuide("Open Wallet to see your balance.", ["credits"], true));
        }
    }

    [Fact]
    public async Task CloudAssistantIsDisclosedAndFallsBackToThePreparedGuide()
    {
        using (var local = Browser())
        {
            Assert.Contains("data-cloud=\"false\"", await local.GetStringAsync("/startups"));
            Assert.DoesNotContain("Anthropic", await local.GetStringAsync("/legal/privacy"));
        }
        var writer = new SimulatedWriter();
        using var cloud = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IGuideWriter>(writer)));
        using var guest = cloud.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        var html = await guest.GetStringAsync("/startups");
        Assert.Contains("data-cloud=\"true\"", html);
        Assert.Contains("cloud AI", html);
        Assert.Contains("Anthropic", await guest.GetStringAsync("/legal/privacy"));
        guest.DefaultRequestHeaders.Add("X-CSRF-TOKEN", Capture(html, "name=\"csrf-token\" content=\"([^\"]+)\""));
        async Task<(HttpStatusCode Code, string Text)> Ask(object body)
        {
            using var response = await guest.PostAsJsonAsync("/assistant/ask", body);
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }
        object[] Turns(int count) => [.. Enumerable.Range(0, count).Select(i => new { question = $"Question {i}", answer = new string('ক', 800) })];

        var written = await Ask(new { question = "How do I join?", quick = true, write = true, history = Turns(4) });
        Assert.Equal(HttpStatusCode.OK, written.Code);
        Assert.Contains("\"written\":true", written.Text);
        // A visitor has no wallet, so naming that guide cannot produce its button.
        Assert.DoesNotContain("/wallet", written.Text);
        Assert.Equal(4, Assert.Single(writer.Asked).History.Count);
        Assert.Null(writer.Asked[0].Viewer);

        Assert.Contains("\"backup\":true", (await Ask(new { question = "Will this fail?", quick = true, write = true })).Text);
        Assert.Equal(HttpStatusCode.BadRequest, (await Ask(new { question = "How do I join?", write = true, history = Turns(5) })).Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await Ask(new { question = "How do I join?", write = true, history = new[] { new { question = "", answer = "" } } })).Code);
        await Ask(new { question = "How do I join?", quick = true });
        Assert.Equal(2, writer.Asked.Count);
    }

    [Fact]
    public async Task AssistantReturnsOnlyAuthorizedNavigationAndRequiresAntiforgery()
    {
        using var founder = await Login(Founder);
        using var investor = await Login(Investor);
        using var guest = Browser();
        var balance = await Balance();
        var question = new { question = "Amar wallet kothay?", topic = "credits", page = "/wallet", quick = true };
        const string path = "/assistant/ask";
        Assert.Equal(HttpStatusCode.BadRequest, (await founder.PostAsJsonAsync(path, question)).StatusCode);
        foreach (var browser in new[] { founder, investor, guest })
        {
            var html = await browser.GetStringAsync("/startups");
            Assert.Contains("id=\"ask-riseup\"", html);
            browser.DefaultRequestHeaders.Add("X-CSRF-TOKEN", Capture(html, "name=\"csrf-token\" content=\"([^\"]+)\""));
            using var response = await browser.PostAsJsonAsync(path, question);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            var result = await response.Content.ReadAsStringAsync();
            Assert.Equal(browser == founder, result.Contains("/wallet"));
            Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsJsonAsync(path, new { question = new string('a', 501) })).StatusCode);
        }
        Assert.Equal(balance, await Balance());
    }

    [Theory]
    [InlineData(LegalStructure.Unregistered, "Unregistered", 0)]
    [InlineData(LegalStructure.SoleProprietorship, "Sole proprietorship", 2)]
    [InlineData(LegalStructure.Partnership, "Partnership", 3)]
    [InlineData(LegalStructure.OnePersonCompany, "One person company", 4)]
    [InlineData(LegalStructure.PrivateLimited, "Private limited", 5)]
    [InlineData(LegalStructure.PublicLimited, "Public limited", 5)]
    [InlineData(LegalStructure.ForeignEntity, "Foreign entity", 2)]
    public async Task VerificationShowsCurrentBusinessStructureAndOnlyItsChecks(LegalStructure structure, string label, int count)
    {
        using var founder = await Login(Founder);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
            (await db.Startups.SingleAsync(s => s.Id == 1)).LegalStructure = structure;
            await db.SaveChangesAsync();
        }

        var html = await founder.GetStringAsync("/verification");
        Assert.Contains("id=\"business-verification\"", html);
        Assert.Contains(label, html);
        Assert.Contains("/settings#legal-structure", html);
        Assert.Contains("id=\"evidence\"", html);
        Assert.Equal(count, Regex.Count(html, @"href=""/profile-evidence/business/\d+"""));
        Assert.Equal(structure == LegalStructure.Partnership, html.Contains("Partnership deed"));
        Assert.Equal(structure == LegalStructure.ForeignEntity, html.Contains("Home-country registration certificate"));
        Assert.Equal(count >= 4, html.Contains("RJSC registration"));
        Assert.Equal(count == 0, html.Contains("No business documents are required"));
        Assert.Equal(count > 0, html.Contains("Add VAT check"));
    }

    [Fact]
    public async Task VerificationKeepsInvestorIdentitySeparateFromFounderForms()
    {
        using var investor = await Login(Investor);
        var html = await investor.GetStringAsync("/verification");
        Assert.Contains("Affiliation", html);
        Assert.Contains("Personal identity", html);
        Assert.DoesNotContain("id=\"business-verification\"", html);
        Assert.DoesNotContain("/profile-evidence/business/", html);
        Assert.DoesNotContain("/settings#legal-structure", html);
    }

    [Fact]
    public async Task BusinessFormsKeepDraftsPrivateAndShowOnlyVerifiedOutcomesToInvestors()
    {
        using var founder = await Login(Founder);
        using var investor = await Login(Investor);
        using var reviewer = await Login("verify@riseup.example");
        using var finance = await Login("finance@riseup.example");
        Assert.Contains("Registration not declared", await investor.GetStringAsync("/startups/1"));
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
            (await db.Startups.SingleAsync(s => s.Id == 1)).LegalStructure = RiseUp.Entities.Common.LegalStructure.SoleProprietorship;
            await db.SaveChangesAsync();
        }
        var declared = await investor.GetStringAsync("/startups/1");
        Assert.Contains("Sole proprietorship", declared);
        Assert.Contains("Self-declared", declared);
        Assert.DoesNotContain("Trade licence verified", declared);
        var dashboard = await founder.GetStringAsync("/profile-evidence");
        var path = Capture(dashboard, @"href=""(/profile-evidence/business/\d+)"" aria-label=""Start form · Trade licence");
        var form = await founder.GetStringAsync(path);
        Assert.DoesNotContain("type=\"file\"", form);
        var data = new Dictionary<string, string> {
            ["version"] = Hidden(form, "version"), ["intent"] = "draft",
            ["fields[licence]"] = "PRIVATE-TL-441", ["fields[issuer]"] = "Council", ["fields[name]"] = "Nodi Freight",
            ["fields[holder]"] = "Private holder", ["fields[activity]"] = "Logistics", ["fields[address]"] = "Office",
            ["fields[date]"] = "2025-01-01", ["fields[expiry]"] = "2038-01-01"
        };
        await Submit(founder, form, path, data);
        var overview = await founder.GetStringAsync("/verification");
        Assert.Contains($"href=\"{path}\" aria-label=\"Continue · Trade licence", overview);
        Assert.DoesNotContain("PRIVATE-TL", overview);
        Assert.DoesNotContain("PRIVATE-TL", await reviewer.GetStringAsync(path));
        Assert.Equal(HttpStatusCode.NotFound, (await investor.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await finance.GetAsync(path)).StatusCode);
        form = await founder.GetStringAsync(path);
        Assert.Contains("PRIVATE-TL-441", form);
        data["version"] = Hidden(form, "version");
        data["intent"] = "submit";
        await Submit(founder, form, path, data);
        var waiting = await founder.GetStringAsync(path);
        Assert.Contains("Submitted for review", waiting);
        Assert.DoesNotContain("name=\"intent\"", waiting);
        var submitted = await reviewer.GetStringAsync(path);
        Assert.Contains("PRIVATE-TL-441", submitted);
        var review = new Dictionary<string, string> { ["version"] = Hidden(submitted, "version"), ["decision"] = "Changes", ["note"] = "Confirm the private holder name" };
        await Submit(reviewer, submitted, path + "/decision", review);
        form = await founder.GetStringAsync(path);
        Assert.Contains("Confirm the private holder name", form);
        data["version"] = Hidden(form, "version");
        data["fields[holder]"] = "Corrected holder";
        await Submit(founder, form, path, data);
        submitted = await reviewer.GetStringAsync(path);
        Assert.Contains("Corrected holder", submitted);
        review["decision"] = "Approved";
        review["version"] = Hidden(submitted, "version");
        review["source"] = "Private council registry";
        review["expires"] = "2038-01-01";
        review["nameMatches"] = "true";
        var keys = new[] { "licence", "issuer", "name", "holder", "activity", "address", "date", "expiry" };
        for (var n = 0; n < keys.Length; n++) review[$"checkedFields[{n}]"] = keys[n];
        await Submit(reviewer, submitted, path + "/decision", review);
        Assert.Equal(HttpStatusCode.Conflict, (await reviewer.PostAsync(path + "/decision", new FormUrlEncodedContent(review))).StatusCode);
        var scopePage = await reviewer.GetStringAsync(path);
        await Submit(reviewer, scopePage, "/profile-evidence/checklist",
            new() { ["scopeFingerprint"] = Hidden(scopePage, "scopeFingerprint"), ["startupId"] = "1", ["confirm"] = "true", ["note"] = "Reviewed applicable trade and tax requirements." });
        var confirmedScope = await reviewer.GetStringAsync(path);
        Assert.Contains("Scope confirmed", confirmedScope);
        Assert.DoesNotContain("Confirm checklist scope", confirmedScope);
        var profile = await investor.GetStringAsync("/startups/1");
        Assert.Contains("1 of 2 checks verified", profile);
        Assert.Contains("1 of 2 required checks verified", await founder.GetStringAsync("/verification"));
        Assert.DoesNotContain("PRIVATE-TL", profile);
        Assert.DoesNotContain("Corrected holder", profile);
        Assert.DoesNotContain("Private council registry", profile);
        Assert.DoesNotContain("Confirm the private holder name", profile);
        var taxPath = Capture(dashboard, @"href=""(/profile-evidence/business/\d+)"" aria-label=""Start form · Tax registration");
        form = await founder.GetStringAsync(taxPath);
        var tax = new Dictionary<string, string> {
            ["version"] = Hidden(form, "version"), ["intent"] = "submit", ["fields[tin]"] = "123456789012",
            ["fields[taxpayer]"] = "Nodi Freight", ["fields[type]"] = "Business", ["fields[zone]"] = "Zone one",
            ["fields[circle]"] = "Circle five", ["fields[address]"] = "Private address"
        };
        await Submit(founder, form, taxPath, tax);
        submitted = await reviewer.GetStringAsync(taxPath);
        await Submit(reviewer, submitted, taxPath + "/decision", new() {
            ["version"] = Hidden(submitted, "version"), ["decision"] = "Proof", ["note"] = "Please show the certificate." });
        form = await founder.GetStringAsync(taxPath);
        Assert.Contains("Please show the certificate.", form);
        tax["version"] = Hidden(form, "version");
        using var upload = new MultipartFormDataContent();
        foreach (var pair in tax) upload.Add(new StringContent(pair.Value), pair.Key);
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        upload.Add(new ByteArrayContent(png) { Headers = { ContentType = new("image/png") } }, "file", "private-proof.png");
        Assert.Equal(HttpStatusCode.Redirect, (await founder.PostAsync(taxPath, upload)).StatusCode);
        submitted = await reviewer.GetStringAsync(taxPath);
        var preview = Capture(submitted, @"action=""(/profile-evidence/\d+/preview)""");
        using var image = await reviewer.PostAsync(preview, new FormUrlEncodedContent(new Dictionary<string, string> {
            ["__RequestVerificationToken"] = Hidden(submitted, "__RequestVerificationToken") }));
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Contains("data:image/png", await image.Content.ReadAsStringAsync());
        submitted = await reviewer.GetStringAsync(taxPath);
        var approval = new Dictionary<string, string> {
            ["version"] = Hidden(submitted, "version"), ["decision"] = "Approved", ["note"] = "All fields match.",
            ["source"] = "Reviewed the tax certificate", ["nameMatches"] = "true"
        };
        var nField = 0;
        foreach (var key in new[] { "tin", "taxpayer", "type", "zone", "circle", "address" })
            approval[$"checkedFields[{nField++}]"] = key;
        await Submit(reviewer, submitted, taxPath + "/decision", approval);
        profile = await investor.GetStringAsync("/startups/1");
        Assert.Contains("Business verified", profile);
        Assert.Contains("Trade licence verified", profile);
        Assert.DoesNotContain("RJSC registration verified", profile);
        Assert.DoesNotContain("123456789012", profile);
        Assert.DoesNotContain("private-proof.png", profile);
        Assert.DoesNotContain("All fields match.", profile);
    }

    [Fact]
    public async Task PitchRecipientsReflectConnectionsAndPendingInvitationsBeforeReview()
    {
        using var founder = await Login(Founder);
        var form = await founder.GetStringAsync("/pitches?tab=send&to=1");
        Assert.Matches("<option value=\"1\"[^>]*data-accepting=\"false\"[^>]*Already connected", form);
        Assert.Matches("<option value=\"4\"[^>]*data-accepting=\"false\"[^>]*Request pending", form);
        Assert.Matches("<option value=\"2\"[^>]*data-accepting=\"true\"", form);
        var results = await founder.GetFromJsonAsync<System.Text.Json.JsonElement>("/search/suggestions?scope=investors&q=Sadia&pitch=true");
        Assert.False(results[0].GetProperty("accepting").GetBoolean());
        Assert.Contains("Already connected", results[0].GetProperty("pitchStatus").GetString());
    }

    [Fact]
    public async Task PitchCanBeCorrectedAndRetriedWithoutLosingTheDraftOrChargingTwice()
    {
        using var founder = await Login(Founder);
        var balance = await Balance();
        var form = await founder.GetStringAsync("/pitches?tab=send&to=2");
        var key = Hidden(form, "idempotencyKey");
        var fields = new Dictionary<string, string>
        {
            ["investorId"] = "2", ["text"] = "Too short", ["idempotencyKey"] = key,
            ["draftId"] = "", ["__RequestVerificationToken"] = Hidden(form, "__RequestVerificationToken")
        };
        using var declined = await founder.PostAsync("/pitches/send", new FormUrlEncodedContent(fields));
        var retry = await declined.Content.ReadAsStringAsync();
        Assert.Contains("at least 20 characters", retry);
        Assert.Equal(balance, await Balance());
        fields["draftId"] = Hidden(retry, "draftId");
        fields["text"] = "We are expanding freight routes and seeking a seed partner for our next depot.";
        Assert.Equal("/pitches?tab=sent", await Submit(founder, retry, "/pitches/send", fields));
        var sent = await founder.GetStringAsync("/pitches?tab=sent");
        Assert.Contains("Pitch delivered", sent);
        Assert.Equal(balance - 1, await Balance());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        Assert.False(await db.PitchDrafts.AnyAsync(d => d.SendKey == key));
        Assert.Single(await db.ConnectionRequests.Where(r => r.IdempotencyKey == $"pitch:1:{key}").ToListAsync());
    }

    [Fact]
    public async Task PitchRetryChargesOnceAndInvestorCanReviewEachReplyBeforeConnecting()
    {
        using var founder = await Login(Founder);
        using var investor = await Login("imran@angel.example");
        var balance = await Balance();
        var form = await founder.GetStringAsync("/pitches?tab=send&to=2");
        const string note = "We are expanding freight routes and seeking a seed partner for our next depot.";
        var key = Hidden(form, "idempotencyKey");
        var pitch = new Dictionary<string, string>
        {
            ["investorId"] = "2", ["text"] = note, ["idempotencyKey"] = key
        };
        Assert.Equal("/pitches?tab=sent", await Submit(founder, form, "/pitches/send", pitch));
        using var retry = await founder.PostAsync("/pitches/send", new FormUrlEncodedContent(pitch));
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var replay = await retry.Content.ReadAsStringAsync();
        Assert.Contains("already delivered", replay);
        Assert.NotEqual(key, Hidden(replay, "idempotencyKey"));
        Assert.Equal(balance - 1, await Balance());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        Assert.Equal(-1, (await db.TokenLedger.SingleAsync(t => t.IdempotencyKey == $"pitch:1:{key}")).Amount);
        var request = await db.ConnectionRequests.AsNoTracking().SingleAsync(r => r.Message == note);
        Assert.Empty(request.AttachedDocuments);
        var room = $"/pitch-room/{request.Id}";
        var inbox = await investor.GetStringAsync("/requests?show=pending");
        Assert.Contains(note, inbox);
        Assert.Contains($"href=\"{room}\"", inbox);

        await Submit(investor, await investor.GetStringAsync(room), room + "/more-info",
            new() { ["text"] = "Monthly deliveries?\r\nActive depots?" });
        Assert.Contains(room + "#information", await founder.GetStringAsync("/requests?show=pending"));
        foreach (var (question, answer) in new[] { ("Monthly deliveries?", "850 deliveries"), ("Active depots?", "Six depots") })
        {
            var page = await founder.GetStringAsync(room);
            var item = Assert.Single(page.Split("</article>"), a => a.Contains(question));
            var reply = Capture(item, $@"action=""({room}/information/\d+/reply)""");
            await Submit(founder, page, reply, new() { ["text"] = answer });
            Assert.Contains(answer, await investor.GetStringAsync(room));
        }
        Assert.DoesNotContain(room, await founder.GetStringAsync("/requests?show=pending"));
        var review = await investor.GetStringAsync(room);
        Assert.Contains("2 of 2 answered", review);
        var chat = await Submit(investor, review, room + "/respond", new() { ["accept"] = "true" });
        Assert.Matches(@"^/conversations/\d+$", chat);
        await Submit(investor, await investor.GetStringAsync(chat), chat + "/messages", new() { ["body"] = "Let us visit the depot." });
        Assert.Contains("Let us visit the depot.", await founder.GetStringAsync(chat));
        Assert.Equal(balance - 1, await Balance());
    }

    [Fact]
    public async Task InvitationRetryUsesOneSlotAndFounderAcceptanceOpensTheSameConnectionForBoth()
    {
        using var founder = await Login(Founder);
        using var investor = await Login("tanvir@deltagp.example");
        var balance = await Balance();
        const string note = "Could we discuss your route growth?";
        var profile = await investor.GetStringAsync("/startups/1");
        var invitation = new Dictionary<string, string> { ["idempotencyKey"] = Hidden(profile, "idempotencyKey"), ["note"] = note };
        Assert.Contains("10 of 10", await investor.GetStringAsync("/requests"));
        await Submit(investor, profile, "/startups/1/invite", invitation);
        await Submit(investor, profile, "/startups/1/invite", invitation);
        Assert.Contains("9 of 10", await investor.GetStringAsync("/requests"));
        var inbox = await founder.GetStringAsync("/requests?show=pending");
        var row = Assert.Single(inbox.Split("</article>"), a => a.Contains(note));
        var accept = Capture(row, @"action=""(/requests/\d+/respond)""");
        var chat = await Submit(founder, row, accept, new() { ["accept"] = "true" });
        Assert.Matches(@"^/conversations/\d+$", chat);
        Assert.Contains("/investments/1/5", await investor.GetStringAsync("/startups/1"));
        Assert.Contains(chat, await founder.GetStringAsync("/investors/5"));
        Assert.DoesNotContain(note, await founder.GetStringAsync("/requests?show=pending"));
        await Submit(founder, await founder.GetStringAsync(chat), chat + "/messages", new() { ["body"] = "Our route volumes doubled." });
        Assert.Contains("Our route volumes doubled.", await investor.GetStringAsync(chat));
        Assert.Equal(balance, await Balance());
    }

    [Fact]
    public async Task ExpandedDemoKeepsExistingWorkAndPublishesOnlySampleApprovals()
    {
        using var guest = Browser();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        var nodi = await db.Startups.SingleAsync(s => s.Name == "Nodi Freight");
        nodi.LegalStructure = RiseUp.Entities.Common.LegalStructure.Partnership;
        var pair = await db.Connections.SingleAsync();
        db.InvestmentRevisions.Add(new() { ConnectionId = pair.Id, ProposedByAccountId = nodi.OwnerAccountId,
            AmountPaisa = 123456700, AsOf = new DateOnly(2025, 1, 1) });
        await db.SaveChangesAsync();
        scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<SeedOptions>>().Value.IncludeNetwork = true;
        await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();

        var edited = WebUtility.HtmlDecode(await guest.GetStringAsync($"/startups/{nodi.Id}"));
        Assert.Contains("Partnership", edited);
        Assert.Contains("Self-declared", edited);
        Assert.DoesNotContain("৳12,34,567", edited);
        Assert.Single(await db.InvestmentRevisions.Where(r => r.ConnectionId == pair.Id).ToListAsync());
        var aruna = await db.Startups.SingleAsync(s => s.Name == "Aruna Dispatch");
        var profile = WebUtility.HtmlDecode(await guest.GetStringAsync($"/startups/{aruna.Id}"));
        Assert.Contains("RJSC registration verified", profile);
        Assert.Contains("6 of 6 checks verified", profile);
        Assert.Contains("confirmed investors", profile);
        Assert.Contains("Document verified by counterparty", profile);
        Assert.DoesNotContain("Demo review completed", profile);
        Assert.DoesNotContain("Demo-Incorporation.pdf", profile);
    }

    [Fact]
    public async Task FundingUsesSeparateInvestorFounderAndAssignedFinanceForms()
    {
        using var investor = await Login(Investor);
        using var founder = await Login(Founder);
        using var finance = await Login("finance@riseup.example");
        using var other = await Login("imran@angel.example");
        var before = await Balance();
        Assert.Contains("/funding/start/1/1", await investor.GetStringAsync("/funding"));
        Assert.DoesNotContain("/funding/start/1/1", await founder.GetStringAsync("/funding"));
        const string start = "/funding/start/1/1";
        var html = await investor.GetStringAsync(start);
        var date = DateTime.UtcNow.ToString("yyyy-MM-dd");
        var url = await Submit(investor, html, start, new()
        {
            ["AgreementTotal"] = "1500000", ["InvestmentType"] = "Equity", ["Round"] = "Seed", ["Declared"] = "true", ["Amount"] = "1200000", ["Agreement"] = "DEMO", ["AgreedOn"] = date,
            ["Purpose"] = "Fleet", ["RequestKey"] = Hidden(html, "RequestKey")
        });
        Assert.StartsWith("/funding/", url);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await investor.PostAsync(url + "/act", new FormUrlEncodedContent(new Dictionary<string, string>()))).StatusCode);
        async Task Act(HttpClient browser, string command, bool list = false, bool disclose = false, string amount = "1200000")
        {
            var page = await browser.GetStringAsync(url);
            Assert.Contains($"value=\"{command}\"", page);
            var next = await Submit(browser, page, url + "/act", new()
            {
                ["Version"] = Hidden(page, "Version"), ["Command"] = command, ["Reference"] = "TEST-123",
                ["Declared"] = "true", ["List"] = list.ToString(), ["Disclose"] = disclose.ToString(),
                ["Amount"] = amount, ["Note"] = "Demo reason", ["ValueDate"] = date, ["Sample"] = "true"
            });
            Assert.Equal(command == "partial-refund" ? "/funding" : url, next);
        }
        Assert.Contains("Open-ended", await founder.GetStringAsync(url));
        Assert.Contains("Review offer", await founder.GetStringAsync("/funding?tab=action"));
        Assert.DoesNotContain($"href=\"{url}\"", await other.GetStringAsync("/funding?tab=action"));
        Assert.Contains("No cases match", await founder.GetStringAsync("/funding?q=nonexistent-case"));
        async Task<string> OpenTab(HttpClient browser, string path) =>
            Capture(await browser.GetStringAsync(path), @"<div data-view=""(\w+)"">");
        Assert.Equal("overview", await OpenTab(founder, "/funding"));
        Assert.Equal("overview", await OpenTab(founder, "/funding?view=unknown"));
        Assert.Equal("agreements", await OpenTab(founder, "/funding?view=agreements"));
        Assert.Equal("cases", await OpenTab(founder, "/funding?tab=action"));
        Assert.Equal("cases", await OpenTab(finance, "/funding"));
        Assert.DoesNotContain("data-view=\"overview\"", await finance.GetStringAsync("/funding"));
        Assert.Contains("Equity", await founder.GetStringAsync(url));
        await Act(founder, "accept");
        Assert.Contains("Complete business verification", await founder.GetStringAsync(url));
        Assert.DoesNotContain("value=\"bank\"", await investor.GetStringAsync(url));
        using (var scope = factory.Services.CreateScope())
            await FundingFixture.VerifyAsync(scope.ServiceProvider.GetRequiredService<RiseUpDbContext>());
        Assert.Contains("Bank transfer only", await investor.GetStringAsync(url));
        await Act(investor, "bank");
        await Act(investor, "receipt");
        var creditPage = await founder.GetStringAsync(url);
        Assert.DoesNotContain("TEST-123", creditPage);
        Assert.Contains("name=\"Declared\"", creditPage);
        await Act(founder, "deposit");
        Assert.DoesNotContain("TEST-123", await founder.GetStringAsync(url));
        Assert.DoesNotContain("TEST-123", await finance.GetStringAsync(url));
        Assert.Contains("Funding review", await finance.GetStringAsync("/funding"));
        await Act(finance, "claim");
        await Act(finance, "match");
        await Act(investor, "agree");
        await Act(founder, "confirm");
        Assert.Contains("Investment confirmed", await investor.GetStringAsync(url));
        using var guest = Browser();
        async Task Profiles(bool listed, bool disclosed)
        {
            foreach (var path in new[] { "/startups/1", "/investors/1" })
            {
                var section = Capture(WebUtility.HtmlDecode(await guest.GetStringAsync(path)), @"id=""confirmed-investments"">([\s\S]*?)</section>");
                Assert.Equal(listed, section.Contains("Simulated"));
                if (path == "/investors/1")
                {
                    var history = Capture(WebUtility.HtmlDecode(await guest.GetStringAsync(path)), @"id=""investments"" class=""sect"">([\s\S]*?)</section>");
                    Assert.Equal(listed, history.Contains("Simulated transfer"));
                    Assert.Equal(listed && !disclosed, history.Contains("Amount private"));
                    Assert.DoesNotContain("TEST-123", history);
                }
                Assert.Equal(disclosed, section.Contains("Demo total"));
                Assert.DoesNotContain("TEST-123", section);
                Assert.DoesNotContain("Disclosed total", section);
                Assert.Equal(disclosed, section.Contains("100% of demo total"));
            }
        }
        await Profiles(false, false);
        await Act(investor, "visibility", true, true);
        var saved = await investor.GetStringAsync(url);
        Assert.Contains("Approval saved", saved);
        Assert.Contains("Awaiting founder approval", saved);
        Assert.Contains("Edit approval", saved);
        Assert.Contains("Withdraw approval", saved);
        Assert.Contains("Your approval needed", await founder.GetStringAsync(url));
        await Profiles(false, false);
        await Act(founder, "visibility", true);
        Assert.Contains("Publicly listed", await investor.GetStringAsync(url));
        Assert.Contains("Amount private", await investor.GetStringAsync(url));
        await Profiles(true, false);
        await Act(founder, "visibility", true, true);
        Assert.Contains("Amount publicly visible", await founder.GetStringAsync(url));
        await Profiles(true, true);
        Assert.Contains("Amount publicly visible", await founder.GetStringAsync("/funding"));
        await Act(investor, "visibility");
        Assert.DoesNotContain("Amount publicly visible", await founder.GetStringAsync("/funding"));
        Assert.Contains("Kept private", await investor.GetStringAsync(url));
        await Profiles(false, false);
        var receipt = await founder.GetStringAsync(url + "/receipt");
        Assert.Contains("SIMULATED", receipt);
        Assert.DoesNotContain("TEST-123", receipt);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(url + "/receipt")).StatusCode);
        Assert.Contains("Funding statement", await investor.GetStringAsync("/funding/statement"));
        Assert.DoesNotContain("TEST-123", await founder.GetStringAsync("/funding/statement"));
        Assert.Contains("Net invested", await investor.GetStringAsync("/funding"));
        Assert.Contains("Net raised", await founder.GetStringAsync("/funding"));
        Assert.DoesNotContain("Net invested", await finance.GetStringAsync("/funding"));
        await Act(founder, "challenge");
        await Act(finance, "claim");
        Assert.DoesNotContain("value=\"partial-refund\"", await founder.GetStringAsync(url));
        await Act(finance, "partial-refund", amount: "125.25");
        Assert.Equal(HttpStatusCode.NotFound, (await finance.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await finance.GetAsync(url + "/receipt")).StatusCode);
        Assert.Contains("Partial refunds", await founder.GetStringAsync(url + "/receipt"));
        var statement = await investor.GetStringAsync("/funding/statement");
        Assert.Contains("Net confirmed", statement);
        Assert.Contains("Funded startups", statement);
        var dashboard = await investor.GetStringAsync("/funding?tab=returned&period=quarter");
        Assert.Contains("Net funding over time", dashboard);
        Assert.Contains("Propose another installment", dashboard);
        Assert.Contains("My recent decisions", await finance.GetStringAsync("/funding"));
        Assert.DoesNotContain("TEST-123", dashboard);
        Assert.False((await finance.GetAsync("/funding/statement.xlsx")).IsSuccessStatusCode);
        using (var book = new System.IO.Compression.ZipArchive(new MemoryStream(await investor.GetByteArrayAsync("/funding/statement.xlsx"))))
        {
            using var reader = new StreamReader(book.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            var xml = await reader.ReadToEndAsync();
            Assert.Contains("1199874.75", xml);
            Assert.DoesNotContain("TEST-123", xml);
        }
        var installment = await investor.GetStringAsync(url);
        Assert.Contains("Your approval needed", installment);
        Assert.DoesNotContain("Withdraw approval", installment);
        Assert.Contains("Propose another installment", installment);
        var nextCase = await Submit(investor, installment, url + "/installment", new()
        {
            ["key"] = Hidden(installment, "key"), ["amount"] = "300000", ["declared"] = "true"
        });
        Assert.NotEqual(url, nextCase);
        Assert.Contains("Review funding terms", await founder.GetStringAsync(nextCase));
        Assert.Equal(before, await Balance());
    }

    [Fact]
    public async Task InvestmentRequiresSeparateMutualConsentForListingAndAmountOnBothProfiles()
    {
        using var founder = await Login(Founder);
        using var investor = await Login(Investor);
        using var guest = Browser();
        const string room = "/investments/1/1";
        async Task CheckProfiles(bool listed, bool amountVisible)
        {
            foreach (var path in new[] { "/startups/1", "/investors/1" })
            {
                var profile = WebUtility.HtmlDecode(await guest.GetStringAsync(path));
                var section = Capture(profile, @"id=""confirmed-investments"">([\s\S]*?)</section>");
                Assert.Equal(listed, section.Contains("Confirmed by both parties"));
                Assert.Equal(listed && !amountVisible, section.Contains("Amount private"));
                Assert.Equal(amountVisible, section.Contains("Disclosed total"));
                Assert.Equal(amountVisible, section.Contains("৳12,34,567.89"));
                Assert.Equal(amountVisible, section.Contains("100% of disclosed total"));
                Assert.Equal(listed && !amountVisible, section.Contains("All amounts are private"));
                if (path == "/investors/1")
                {
                    Assert.Equal(listed, section.Contains("href=\"/startups/1\""));
                    Assert.Contains("Visible to verified founders only", section);
                    Assert.True(profile.IndexOf("id=\"confirmed-investments\"") < profile.IndexOf("id=\"investment-focus\""));
                    Assert.True(profile.IndexOf("id=\"investment-focus\"") < profile.IndexOf("id=\"publications\""));
                    continue;
                }
                Assert.Contains("Funding requirements are visible to verified investors", section);
                Assert.True(profile.IndexOf("id=\"confirmed-investments\"") < profile.IndexOf("id=\"traction-title\""));
                Assert.True(profile.IndexOf("id=\"business-verification\"") < profile.IndexOf("id=\"publications\""));
            }
        }

        var form = await investor.GetStringAsync(room);
        await Submit(investor, form, room + "/propose", new()
        {
            ["previousId"] = Hidden(form, "previousId"), ["amount"] = "1234567.89", ["asOf"] = Hidden(form, "asOf")
        });
        Assert.Contains("Awaiting confirmation", await investor.GetStringAsync(room));
        var review = await founder.GetStringAsync(room);
        var revision = Capture(review, $@"action=""({room}/\d+)/decide""");
        await Submit(founder, review, revision + "/decide", new() { ["publish"] = "true" });
        Assert.Contains("Confirmed investment", await investor.GetStringAsync(room));
        await CheckProfiles(false, false);
        async Task Consent(HttpClient party, bool list, bool amount)
        {
            var fields = new Dictionary<string, string>();
            if (list) fields["publish"] = "true";
            if (amount) fields["showAmount"] = "true";
            await Submit(party, await party.GetStringAsync(room), revision + "/publication", fields);
        }

        await Consent(investor, true, true);
        var saved = await investor.GetStringAsync(room);
        Assert.Contains("Approval saved", saved);
        Assert.Contains("Awaiting founder approval", saved);
        Assert.Contains("Edit approval", saved);
        Assert.Contains("Withdraw approval", saved);
        Assert.Contains("Your approval needed", await founder.GetStringAsync(room));
        await CheckProfiles(false, false);
        await Consent(founder, true, false);
        var listed = await investor.GetStringAsync(room);
        Assert.Contains("Publicly listed", listed);
        Assert.Contains("Amount private", listed);
        await CheckProfiles(true, false);
        await Consent(founder, true, true);
        Assert.Contains("Amount publicly visible", await investor.GetStringAsync(room));
        await CheckProfiles(true, true);
        await Consent(investor, false, false);
        Assert.Contains("Kept private", await investor.GetStringAsync(room));
        Assert.DoesNotContain("Publicly listed", await founder.GetStringAsync(room));
        await CheckProfiles(false, false);
    }

    [Fact]
    public async Task OwnerCanAssignExistingAndFutureChatsThenDeactivateAndRestoreAMember()
    {
        using var founder = await Login(Founder);
        using var investor = await Login(Investor);
        var form = await founder.GetStringAsync("/team");
        const string email = "route.lead@nodifreight.example";
        const string password = "Dispatch#2026";
        var group = Hidden(form, "GroupIds");
        var chat = "/conversations/" + group;
        var member = new Dictionary<string, string>
        {
            ["FullName"] = "Route Lead", ["Designation"] = "Logistics Lead", ["Username"] = "route.lead",
            ["Email"] = email, ["Password"] = password, ["GroupMode"] = "Selected", ["GroupIds"] = group
        };
        await Submit(founder, form, "/team", member);
        var members = await founder.GetStringAsync("/team");
        var row = Assert.Single(members.Split("</article>"), a => a.Contains(email));
        var id = Capture(row, @"action=""/team/(\d+)/deactivate""");
        using var team = await Login(email, password);
        const string message = "I can coordinate the depot visit.";
        await Submit(team, await team.GetStringAsync(chat), chat + "/messages", new() { ["body"] = message });
        Assert.Contains(message, await investor.GetStringAsync(chat));

        member["Password"] = "";
        member["GroupMode"] = "AllExcept";
        await Submit(founder, await founder.GetStringAsync("/team?edit=" + id), $"/team/{id}/edit", member);
        Assert.DoesNotContain($"href=\"{chat}\"", await team.GetStringAsync("/conversations"));

        // Accept the seeded invitation after the owner selected All except the original chat.
        var requests = await founder.GetStringAsync("/requests?show=pending");
        var accept = Capture(requests, @"action=""(/requests/\d+/respond)""");
        var future = await Submit(founder, requests, accept, new() { ["accept"] = "true" });
        Assert.Matches(@"^/conversations/\d+$", future);
        Assert.NotEqual(chat, future);
        Assert.Contains($"href=\"{future}\"", await team.GetStringAsync("/conversations"));
        await Submit(founder, await founder.GetStringAsync("/team"), $"/team/{id}/deactivate", new());
        using var stale = await team.GetAsync(future);
        Assert.Equal(HttpStatusCode.Redirect, stale.StatusCode);
        Assert.Contains("/login", stale.Headers.Location!.ToString());
        await Submit(founder, await founder.GetStringAsync("/team"), $"/team/{id}/reactivate", new() { ["restore"] = "true" });
        using var restored = await Login("route.lead", password);
        var chats = await restored.GetStringAsync("/conversations");
        Assert.Contains($"href=\"{future}\"", chats);
        Assert.DoesNotContain($"href=\"{chat}\"", chats);
    }

    [Fact]
    public async Task ReportMovesFromInvestorToModeratorHistoryAndSuperAdminAudit()
    {
        using var investor = await Login(Investor);
        var profile = await investor.GetStringAsync("/startups/1");
        var report = Assert.Single(profile.Split("</form>"), f => f.Contains("action=\"/reports\""));
        Assert.Matches(@"<textarea[^>]*name=""reason""[^>]*required", report);
        const string reason = "The profile lists a business address that needs review.";
        await Submit(investor, report, "/reports", new()
        {
            ["kind"] = Hidden(report, "kind"), ["target"] = Hidden(report, "target"), ["reason"] = reason
        });
        using var moderator = await Login("moderator@riseup.example");
        var queue = await moderator.GetStringAsync("/admin/reports");
        Assert.Contains("startup:1", queue);
        Assert.Contains(reason, queue);
        var id = Capture(queue, @"action=""/admin/reports/(\d+)/resolve""");
        const string resolution = "Reviewed the startup profile and found no issue.";
        await Submit(moderator, queue, $"/admin/reports/{id}/resolve", new() { ["actioned"] = "false", ["note"] = resolution });
        Assert.DoesNotContain($"/admin/reports/{id}/resolve", await moderator.GetStringAsync("/admin/reports"));
        using var admin = await Login("super@riseup.example");
        var audit = await admin.GetStringAsync("/admin/audit");
        Assert.Contains($"report:{id}", audit);
        Assert.Contains(resolution, audit);
        var history = await moderator.GetStringAsync("/admin/reports?history=true");
        Assert.Contains($"#{id}", history);
        Assert.Contains("Dismissed", history);
        Assert.Contains(resolution, history);
    }

    [Fact]
    public async Task RetryingTheSameFinanceFormPostsOneAdjustmentAndOneAuditEntry()
    {
        using var finance = await Login("finance@riseup.example");
        using var founder = await Login(Founder);
        using var admin = await Login("super@riseup.example");
        var before = await Balance();
        const string reason = "Credit correction for the April delivery.";
        var form = await finance.GetStringAsync("/admin/finance");
        var fields = new Dictionary<string, string>
        {
            ["startupId"] = "1", ["bucket"] = "Purchased", ["amount"] = "3", ["reason"] = reason,
            ["adjustmentId"] = Hidden(form, "adjustmentId")
        };
        const string action = "/admin/finance/adjust";
        await Submit(finance, form, action, fields);
        await Submit(finance, form, action, fields);
        Assert.Equal(before + 3, await Balance());
        Assert.Equal(1, Regex.Count(await founder.GetStringAsync("/wallet"), Regex.Escape(reason)));
        Assert.Equal(1, Regex.Count(await admin.GetStringAsync("/admin/audit"), Regex.Escape(reason)));

        var fresh = await finance.GetStringAsync("/admin/finance");
        fields["adjustmentId"] = Hidden(fresh, "adjustmentId");
        await Submit(finance, fresh, action, fields);
        Assert.Equal(before + 6, await Balance());
        fields.Remove("adjustmentId");
        await Submit(finance, fresh, action, fields);
        Assert.Equal(before + 6, await Balance());
    }

    [Theory]
    [InlineData(Founder, "/conversations /library /team /wallet")]
    [InlineData(Investor, "/conversations /library /shortlist")]
    [InlineData("rafi@nodifreight.example", "/conversations")]
    [InlineData("verify@riseup.example", "/admin /admin/verification /admin/profile-changes")]
    [InlineData("finance@riseup.example", "/admin /admin/finance")]
    [InlineData("moderator@riseup.example", "/admin /admin/reports")]
    [InlineData("super@riseup.example", "/admin /admin/verification /admin/profile-changes /admin/audit")]
    public async Task PermissionMatrixForWorkspaceAndAdminPages(string email, string permitted)
    {
        using var browser = await Login(email);
        var allowed = permitted.Split(' ').ToHashSet();
        string[] pages = ["/conversations", "/library", "/team", "/wallet", "/shortlist", "/admin", "/admin/verification",
            "/admin/profile-changes", "/admin/finance", "/admin/reports", "/admin/audit"];
        foreach (var page in pages)
        {
            using var response = await browser.GetAsync(page);
            var expected = allowed.Contains(page) ? HttpStatusCode.OK : HttpStatusCode.Redirect;
            Assert.True(response.StatusCode == expected, $"{email} on {page} expected {expected}, got {response.StatusCode}.");
            if (!allowed.Contains(page)) Assert.Equal("/account/access-denied", response.Headers.Location?.AbsolutePath);
        }
    }

    [Fact]
    public async Task OnlyBlockingParticipantSeesUnblockInConversation()
    {
        using var investor = await Login(Investor);
        using var founder = await Login(Founder);
        using var member = await Login("rafi@nodifreight.example");
        const string chat = "/conversations/1";
        const string action = chat + "/block";
        await Submit(investor, await investor.GetStringAsync(chat), action, new() { ["blocked"] = "true" });
        Assert.DoesNotContain(action, await founder.GetStringAsync(chat));
        Assert.DoesNotContain(action, await member.GetStringAsync(chat));
        var page = await investor.GetStringAsync(chat);
        Assert.Contains(">Unblock</button>", page);
        await Submit(investor, page, action, new() { ["blocked"] = "false" });
        Assert.Contains(action, await founder.GetStringAsync(chat));
    }

    [Fact]
    public async Task IncompleteDecisionNeverDeclinesAPitch()
    {
        using var investor = await Login(Investor);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        var id = await db.ConnectionRequests.Where(r => r.IdempotencyKey == "seed:r4").Select(r => r.Id).SingleAsync();
        foreach (var path in new[] { "/requests", $"/pitch-room/{id}" })
        {
            var page = await investor.GetStringAsync(path);
            var action = path == "/requests" ? $"/requests/{id}/respond" : $"{path}/respond";
            await Submit(investor, page, action, new());
            await Submit(investor, page, action, new() { ["accept"] = "undecided" });
            Assert.Equal(Entities.Common.RequestStatus.Pending, await db.ConnectionRequests.Where(r => r.Id == id).Select(r => r.Status).SingleAsync());
        }
    }

    [Fact]
    public async Task MissingChatSwitchValuesLeaveMuteAndBlockInPlace()
    {
        using var founder = await Login(Founder);
        const string chat = "/conversations/1";
        foreach (var (action, field) in new[] { ("mute", "muted"), ("block", "blocked") })
        {
            var path = $"{chat}/{action}";
            await Submit(founder, await founder.GetStringAsync(chat), path, new() { [field] = "true" });
            var page = await founder.GetStringAsync(chat);
            using var invalid = await founder.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = Hidden(page, "__RequestVerificationToken")
            }));
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        var current = await founder.GetStringAsync(chat);
        Assert.Contains(">Unmute</button>", current);
        Assert.Contains(">Unblock</button>", current);
    }

    [Fact]
    public async Task MeetingFormsRequireMatchingChatAndCalendarUsesConfirmedDhakaTime()
    {
        using var founder = await Login(Founder);
        using var investor = await Login(Investor);
        using var team = await Login("rafi.ops");
        const string chat = "/conversations/1";
        const string propose = chat + "/meetings";
        var start = DateTime.UtcNow.Date.AddDays(2).AddHours(7);
        var dhaka = start.AddHours(6).ToString("yyyy-MM-ddTHH:mm");
        var agenda = "Freight, logistics; next steps\r\n" + string.Concat(Enumerable.Repeat("ঢাকা ", 14));
        var form = await founder.GetStringAsync(chat);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        var before = await db.Meetings.CountAsync();
        using var incomplete = await founder.PostAsync(propose, new FormUrlEncodedContent(
            [new("__RequestVerificationToken", Hidden(form, "__RequestVerificationToken")), new("slots", dhaka), new("slots", "invalid")]));
        Assert.Equal(before, await db.Meetings.CountAsync());
        await Submit(founder, form, propose, new() { ["slots"] = dhaka, ["agenda"] = agenda });
        var id = await db.Meetings.MaxAsync(m => m.Id);
        var path = $"/meetings/{id}/accept";
        var calendar = $"/meetings/{id}/calendar.ics";
        var page = await investor.GetStringAsync(chat);
        Assert.DoesNotContain(path, await team.GetStringAsync(chat));
        Assert.Contains(path, page);
        Assert.Equal(HttpStatusCode.NotFound, (await investor.GetAsync(calendar)).StatusCode);
        await Submit(investor, page, path, new() { ["conversationId"] = "1", ["slotTicks"] = "-1" });
        await Submit(investor, page, path, new() { ["conversationId"] = "999", ["slotTicks"] = start.Ticks.ToString() });
        Assert.Equal(HttpStatusCode.NotFound, (await investor.GetAsync(calendar)).StatusCode);
        await Submit(investor, page, path, new() { ["conversationId"] = "1", ["slotTicks"] = start.Ticks.ToString() });
        using var download = await team.GetAsync(calendar);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.True(download.Headers.CacheControl?.NoStore);
        var ics = await download.Content.ReadAsStringAsync();
        Assert.Contains($"DTSTART:{start:yyyyMMddTHHmmssZ}", ics);
        Assert.Contains($"DTEND:{start.AddMinutes(45):yyyyMMddTHHmmssZ}", ics);
        Assert.DoesNotContain('\r', ics.Replace("\r\n", ""));
        Assert.All(ics.Split("\r\n"), line => Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(line), 0, 75));
        Assert.Contains(@"DESCRIPTION:Freight\, logistics\; next steps\nঢাকা", ics.Replace("\r\n ", ""));
        var cancel = $"/meetings/{id}/cancel";
        await Submit(founder, await founder.GetStringAsync(chat), cancel, new() { ["conversationId"] = "999" });
        Assert.Equal(HttpStatusCode.OK, (await investor.GetAsync(calendar)).StatusCode);
        await Submit(founder, await founder.GetStringAsync(chat), cancel, new() { ["conversationId"] = "1" });
        Assert.Equal(HttpStatusCode.NotFound, (await investor.GetAsync(calendar)).StatusCode);
    }

    [Fact]
    public async Task ArchivedChatRetainsPrivateAttachmentForParticipants()
    {
        using var founder = await Login(Founder);
        using var investor = await Login(Investor);
        using var outsider = await Login("imran@angel.example");
        const string chat = "/conversations/1";
        var page = await founder.GetStringAsync(chat);
        var bytes = "%PDF-1.4 sample"u8.ToArray();
        using var form = new MultipartFormDataContent
        {
            { new StringContent(Hidden(page, "__RequestVerificationToken")), "__RequestVerificationToken" },
            { new StringContent("Archived report"), "body" },
            { new ByteArrayContent(bytes) { Headers = { ContentType = new("application/pdf") } }, "file", "report.pdf" }
        };
        using var sent = await founder.PostAsync(chat + "/messages", form);
        Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
        await Submit(founder, await founder.GetStringAsync(chat), chat + "/archive", new() { ["archived"] = "true" });
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        var message = await db.Messages.Include(m => m.Attachment).SingleAsync(m => m.Body == "Archived report");
        Assert.Equal(Entities.Common.ScanStatus.Clean, message.Attachment!.ScanStatus);
        var path = $"/media/{message.AttachmentId}?download=true";
        Assert.Contains("report.pdf", await investor.GetStringAsync(chat));
        Assert.Equal(bytes, await investor.GetByteArrayAsync(path));
        Assert.Equal(bytes, await founder.GetByteArrayAsync(path));
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(path)).StatusCode);
    }

    private static async Task UploadLibraryFile(HttpClient founder, string name, string kind, byte[]? bytes = null)
    {
        var page = await founder.GetStringAsync("/library");
        using var form = new MultipartFormDataContent
        {
            { new StringContent(Hidden(page, "__RequestVerificationToken")), "__RequestVerificationToken" },
            { new StringContent(kind), "kind" },
            { new ByteArrayContent(bytes ?? "%PDF-1.4 sample"u8.ToArray()), "file", name }
        };
        using var sent = await founder.PostAsync("/library/upload", form);
        Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
    }

    [Fact]
    public async Task ConfidentialLibraryRequiresExplicitGrantAndRevokeChoices()
    {
        using var founder = await Login(Founder);
        using var investor = await Login(Investor);
        using var outsider = await Login("imran@angel.example");
        await UploadLibraryFile(founder, "forecast.pdf", "Supporting");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        var id = await db.PrivateDocuments.Where(d => d.FileName == "forecast.pdf").Select(d => d.Id).SingleAsync();
        var grant = $"/library/{id}/grant";
        var file = $"/library/{id}/download";
        var initial = await founder.GetStringAsync("/library");
        var recipient = Hidden(initial, "investorId");
        Dictionary<string, string> Choice(bool flag) => new() { ["grant"] = flag.ToString(), ["investorId"] = recipient };
        await Submit(founder, initial, grant, Choice(true));
        Assert.Empty(await db.DocumentAccessGrants.Where(g => g.DocumentId == id).ToListAsync());
        await scope.ServiceProvider.GetRequiredService<Facade.ConfidentialDocuments.IDocumentFacade>().ProcessScanQueueAsync();
        var clean = await founder.GetStringAsync("/library");
        for (var i = 0; i < 2; i++) await Submit(founder, clean, grant, Choice(true));
        Assert.Equal(1, await db.Notifications.CountAsync(n => n.Link == $"/library#document-{id}"));
        Assert.False(await db.Outbox.AnyAsync(e => e.Type == "notification.email" && e.Payload.Contains("forecast.pdf")));
        Assert.Contains("forecast.pdf", await investor.GetStringAsync("/library"));
        Assert.DoesNotContain("forecast.pdf", await outsider.GetStringAsync("/library"));
        Assert.Equal(HttpStatusCode.Redirect, (await outsider.GetAsync(file)).StatusCode);
        using var incomplete = await founder.PostAsync(grant, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Hidden(clean, "__RequestVerificationToken"), ["investorId"] = recipient
        }));
        Assert.Equal(HttpStatusCode.BadRequest, incomplete.StatusCode);
        using var allowed = await investor.GetAsync(file);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.True(allowed.Headers.CacheControl?.NoStore);
        Assert.Equal("%PDF-1.4 sample", await allowed.Content.ReadAsStringAsync());
        await Submit(founder, await founder.GetStringAsync("/library"), grant, Choice(false));
        Assert.DoesNotContain("forecast.pdf", await investor.GetStringAsync("/library"));
        Assert.Equal(HttpStatusCode.Redirect, (await investor.GetAsync(file)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await investor.GetAsync($"/library/{id}/preview")).StatusCode);
    }

    [Fact]
    public async Task OwnerCanRemoveAnOldLibraryDeckAndUploadItsReplacement()
    {
        using var founder = await Login(Founder);
        await UploadLibraryFile(founder, "old.pdf", "PitchDeck");
        var page = await founder.GetStringAsync("/library");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        var id = await db.PrivateDocuments.Where(d => d.FileName == "old.pdf").Select(d => d.Id).SingleAsync();
        var action = $"/library/{id}/delete";
        Assert.Contains($"action=\"{action}\"", page);
        using var unconfirmed = await founder.PostAsync(action, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Hidden(page, "__RequestVerificationToken")
        }));
        Assert.Equal(HttpStatusCode.BadRequest, unconfirmed.StatusCode);
        Assert.True(await db.PrivateDocuments.AnyAsync(d => d.Id == id));
        await Submit(founder, page, action, new() { ["confirmed"] = "true" });
        await UploadLibraryFile(founder, "replacement.pdf", "PitchDeck");
        var updated = await founder.GetStringAsync("/library");
        Assert.DoesNotContain("old.pdf", updated);
        Assert.Contains("replacement.pdf", updated);
        Assert.Equal(HttpStatusCode.Redirect, (await founder.GetAsync($"/library/{id}/download")).StatusCode);
    }

    [Fact]
    public async Task FinancialLibraryPreviewRequiresCurrentAgreementAndReturnsWatermarkedPdf()
    {
        using var founder = await Login(Founder);
        using var investor = await Login(Investor);
        using var pdf = new PdfSharp.Pdf.PdfDocument();
        pdf.AddPage();
        using var source = new MemoryStream();
        pdf.Save(source, false);
        var original = source.ToArray();
        await UploadLibraryFile(founder, "terms.pdf", "Supporting", original);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        await scope.ServiceProvider.GetRequiredService<Facade.ConfidentialDocuments.IDocumentFacade>().ProcessScanQueueAsync();
        var id = await db.PrivateDocuments.Where(d => d.FileName == "terms.pdf").Select(d => d.Id).SingleAsync();
        var path = $"/library/{id}";
        var library = await founder.GetStringAsync("/library");
        await Submit(founder, library, path + "/category", new() { ["kind"] = "Financial" });
        await Submit(founder, library, path + "/grant", new() { ["investorId"] = Hidden(library, "investorId"), ["grant"] = "true" });
        var prompt = await investor.GetStringAsync(path + "/preview");
        Assert.Contains("Accept and preview", prompt);
        var version = Hidden(prompt, "version");
        using var stale = await investor.PostAsync(path + "/nda", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Hidden(prompt, "__RequestVerificationToken"),
            ["version"] = "expired", ["preview"] = "true", ["accepted"] = "true"
        }));
        Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
        Assert.Contains("Accept and preview", await investor.GetStringAsync(path + "/preview"));
        for (var i = 0; i < 2; i++)
            Assert.Equal(path + "/preview", await Submit(investor, prompt, path + "/nda",
                new() { ["version"] = version, ["preview"] = "true", ["accepted"] = "true" }));
        Assert.Equal(1, await db.AdminAudit.CountAsync(a => a.Action == "NDA accepted"));
        using var preview = await investor.GetAsync(path + "/preview");
        Assert.Equal("application/pdf", preview.Content.Headers.ContentType?.MediaType);
        Assert.True(preview.Headers.CacheControl?.NoStore);
        var copy = await preview.Content.ReadAsByteArrayAsync();
        Assert.True(copy.AsSpan().StartsWith("%PDF"u8));
        Assert.NotEqual(original, copy);
        Assert.Equal(original, await founder.GetByteArrayAsync(path + "/download"));
    }

    [Fact]
    public async Task PostFormsRequireExplicitIntentAndOwnerCanWithdrawPublication()
    {
        using var founder = await Login(Founder);
        using var investor = await Login(Investor);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        const string path = "/my-posts";
        var page = await founder.GetStringAsync(path);
        var fields = new Dictionary<string, string>
        {
            ["title"] = "Warehouse launch", ["body"] = "Our newest warehouse is ready for customers.", ["category"] = "Products",
            ["__RequestVerificationToken"] = Hidden(page, "__RequestVerificationToken")
        };
        using var invalid = await founder.PostAsync(path, new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.False(await db.Posts.AnyAsync(p => p.LiveTitle == "Warehouse launch"));
        fields["intent"] = "publish";
        await Submit(founder, page, path, fields);
        var id = await db.Posts.Where(p => p.LiveTitle == "Warehouse launch").Select(p => p.Id).SingleAsync();
        var remove = $"{path}/{id}/remove";
        var studio = await founder.GetStringAsync(path);
        Assert.Contains(remove, studio);
        Assert.DoesNotContain(remove, await investor.GetStringAsync(path));
        Assert.Contains("Warehouse launch", await investor.GetStringAsync($"/posts/{id}"));
        await Submit(founder, studio, remove, new() { ["confirmed"] = "true" });
        Assert.True(await db.Posts.AnyAsync(p => p.Id == id && p.IsHidden));
        Assert.DoesNotContain(remove, await founder.GetStringAsync(path));
        Assert.Equal(HttpStatusCode.NotFound, (await investor.GetAsync($"/posts/{id}")).StatusCode);
    }

    [Fact]
    public async Task PromotionFormRequiresCurrentPriceAndCannotBeReplayedAfterExpiry()
    {
        using var owner = await Login(Founder);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RiseUpDbContext>();
        const string studio = "/my-posts";
        await Submit(owner, await owner.GetStringAsync(studio), studio, new()
        {
            ["intent"] = "publish", ["category"] = "Products", ["title"] = "Port expansion",
            ["body"] = "A second loading bay opens this week."
        });
        var id = await db.Posts.Where(p => p.LiveTitle == "Port expansion").Select(p => p.Id).SingleAsync();
        var path = $"{studio}/{id}/promote";
        var page = await owner.GetStringAsync(studio);
        var form = Capture(page, $"(<form[^>]+action=\"{path}\"[\\s\\S]*?</form>)");
        Assert.Contains("Confirm promotion", form);
        Assert.Contains("value=\"1:3\"", form);
        var request = Hidden(form, "requestId");
        var before = await Balance();
        await Submit(owner, page, path, new() { ["package"] = "1:2", ["requestId"] = request });
        Assert.Equal(before, await Balance());
        Task<string> Buy() => Submit(owner, page, path, new() { ["package"] = "1:3", ["requestId"] = request });
        var destination = await Buy();
        Assert.Equal(before - 3, await Balance());
        var promo = await db.Promotions.SingleAsync(p => p.PostId == id);
        Assert.Equal($"/campaigns#campaign-{promo.Id}", destination);
        var library = await owner.GetStringAsync(studio);
        Assert.Contains($"href=\"{destination}\"", library);
        Assert.Contains("href=\"/campaigns\"", await owner.GetStringAsync(studio + "?tab=reels"));
        var campaigns = await owner.GetStringAsync("/campaigns");
        Assert.Contains($"id=\"campaign-{promo.Id}\"", campaigns);
        Assert.Contains("Port expansion", campaigns);
        Assert.Contains("Impressions", campaigns);
        Assert.DoesNotContain($"id=\"campaign-{promo.Id}\"", await owner.GetStringAsync("/campaigns?status=Completed"));
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync("/campaigns?status=999")).StatusCode);
        using var investor = await Login(Investor);
        Assert.DoesNotContain("href=\"/campaigns\"", await investor.GetStringAsync(studio));
        Assert.False((await investor.GetAsync("/campaigns")).IsSuccessStatusCode);
        promo.LastTickUtc = DateTime.UtcNow.AddDays(-2);
        await db.SaveChangesAsync();
        await Buy();
        Assert.Equal(before - 3, await Balance());
        Assert.Equal(1, await db.TokenLedger.CountAsync(l => l.Reference == $"post:{id}"));
        Assert.Equal(1, await db.Promotions.CountAsync(p => p.PostId == id));
        Assert.Contains($"id=\"campaign-{promo.Id}\"", await owner.GetStringAsync("/campaigns?status=Completed"));
        await Submit(owner, library, $"{studio}/{id}/remove", new() { ["confirmed"] = "true" });
        var history = await owner.GetStringAsync("/campaigns");
        Assert.Contains($"id=\"campaign-{promo.Id}\"", history);
        Assert.Contains("Removed post", history);
        Assert.DoesNotContain($"href=\"/posts/{id}\"", history);
    }
}

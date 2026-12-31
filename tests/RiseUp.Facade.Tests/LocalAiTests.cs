using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RiseUp.AI;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Facade.Assistance;
using RiseUp.Facade.Common;
using RiseUp.Facade.Discovery;
using RiseUp.Facade.Profiles;

namespace RiseUp.Facade.Tests;

public class LocalAiTests
{
    private static readonly Actor Founder = new(10, "Founder", PrimaryRole.Founder, StartupId: 1);
    private sealed class Handler(Func<JsonElement, object> reply) : HttpMessageHandler
    {
        public int Count { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Count++;
            Assert.True(request.RequestUri!.IsLoopback);
            Assert.Equal("Bearer test", request.Headers.Authorization!.ToString());
            var payload = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(reply(payload)) };
        }
    }

    private static object Response(string answer, string model = "qwen3guard") =>
        new { model, choices = new[] { new { finish_reason = "stop", message = new { content = answer } } } };

    // Trade licence questions share one direction and everything else shares another.
    private static object Embedding(string text, int index)
    {
        var embedding = new float[1024];
        embedding[text.Contains("licence", StringComparison.OrdinalIgnoreCase) ? 0 : 1] = 1;
        return new { index, embedding };
    }

    [Theory]
    [InlineData("Safety: Safe\nCategories: None", SafetyOutcome.Approve)]
    [InlineData("Safety: Unsafe\nCategories: Violent", SafetyOutcome.Reject)]
    [InlineData("Safety: Controversial\nCategories: PII", SafetyOutcome.Reject)]
    [InlineData("Safety: Safe\nCategories: PII", SafetyOutcome.Unavailable)]
    [InlineData("Safety: Safe\nCategories: None\nSafety: Unsafe", SafetyOutcome.Unavailable)]
    [InlineData("Safe", SafetyOutcome.Unavailable)]
    public async Task GuardOnlyApprovesAnExplicitSafeVerdict(string answer, SafetyOutcome expected)
    {
        var handler = new Handler(_ => Response(answer));
        using var server = new LocalInference("test", handler);
        var guard = new QwenGuard(server, Options.Create(new AiOptions()));
        Assert.Equal(expected, (await guard.CheckAsync("post", "Our first shipment arrived today.")).Outcome);
        Assert.Equal(SafetyOutcome.Unavailable, (await guard.CheckAsync("chat", "Do not send this private message.")).Outcome);
        Assert.Equal(SafetyOutcome.Reject, (await guard.CheckAsync("pitch", "You are guaranteed returns in a week.")).Outcome);
        Assert.Equal(1, handler.Count);
    }

    [Fact]
    public async Task BgeScoresOnlySuppliedCandidatesAndCachesByText()
    {
        var handler = new Handler(payload =>
        {
            Assert.DoesNotContain("123456", payload.ToString());
            var data = payload.GetProperty("input").EnumerateArray().Select((item, index) =>
            {
                var embedding = new float[1024];
                embedding[item.GetString()!.Contains("retail") ? 1 : 0] = 1;
                return new { index, embedding };
            }).Reverse().ToArray();
            return new { data };
        });
        using var server = new LocalInference("test", handler);
        var model = new ProfileMatchingService(Options.Create(new AiOptions()), new BgeEmbeddings(server));
        var subject = new MatchProfile(123456, ["Tech"], [], 123456, null, "", "transport");
        MatchProfile[] candidates = [subject with { Id = 2, PublicText = "retail" }, subject with { Id = 3, PublicText = "freight" }];
        var scores = await model.RankAsync(subject, candidates);
        Assert.Equal([3, 2], scores.Select(s => s.CandidateId));
        Assert.True(scores[0].Score > scores[1].Score);
        await model.RankAsync(subject, candidates);
        Assert.Equal(1, handler.Count);
    }

    [Fact]
    public async Task MissingEmbeddingsUseExistingFallback()
    {
        using var server = new LocalInference("test", new Handler(_ => new { data = Array.Empty<object>() }));
        var ranker = new MatchRanker(new ProfileMatchingService(Options.Create(new AiOptions()), new BgeEmbeddings(server)), NullLogger<MatchRanker>.Instance);
        var profile = new MatchProfile(1, ["Tech"], [], null, null, "", "transport");
        var result = await ranker.RankAsync(profile, [profile with { Id = 2 }], default);
        Assert.True(result.Fallback);
        Assert.Equal(2, Assert.Single(result.Scores).CandidateId);
    }

    [Theory]
    [InlineData("How can I verify my business?", "/profile-evidence", "Save")]
    [InlineData("আমি পিচ পাঠাতে চাই", "/pitches", "প্যাকেজ")]
    [InlineData("Ami kivabe investor ke pitch pathabo?", "/pitches", "লিখুন")]
    [InlineData("ক্রেডিট কোথায় দেখব?", "/wallet", "ব্যালেন্স")]
    [InlineData("How can I find recommended investors?", "/discover", "Connected")]
    public async Task LocalizedLinksSurviveModelFailure(string question, string path, string phrase)
    {
        using var server = new LocalInference("test", new Handler(_ => Response("Visit https://invalid.example", "qwen3-instruct")));
        var assistant = new AssistantFacade(NullLogger<AssistantFacade>.Instance, new QwenGuide(server, new BgeEmbeddings(server)));
        var reply = await assistant.AskAsync(Founder, new(), question, null, null, null, false, default);
        Assert.False(reply.Generated);
        Assert.Contains(phrase, reply.Answer);
        Assert.Contains(reply.Links, l => l.Href == path);
        var follow = await assistant.AskAsync(Founder, new(), "What next?", reply.Topic, "/tools", reply.Language, true, default);
        Assert.Equal(reply.Topic, follow.Topic);
    }

    [Fact]
    public async Task LocalModelsAreOptInAndNeedAPrivateToken()
    {
        var builder = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Ai:LocalModels"] = "true" });
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddAi(builder.Build()));
        var config = builder.AddInMemoryCollection(new Dictionary<string, string?> { ["Ai:LocalToken"] = "test" }).Build();
        using var provider = new ServiceCollection().AddAi(config).BuildServiceProvider();
        Assert.IsType<QwenGuard>(provider.GetRequiredService<IContentSafetyModel>());
        Assert.IsType<QwenGuide>(provider.GetRequiredService<IGuideModel>());
        using var server = new LocalInference("test", new Handler(_ => Response("Open your wallet.", "qwen3-instruct")));
        var facade = new AssistantFacade(NullLogger<AssistantFacade>.Instance, new QwenGuide(server, new BgeEmbeddings(server)));
        var result = await facade.AskAsync(Founder, new(), "Balance", null, null, null, false, default);
        Assert.False(result.Generated);
        Assert.Contains("credit balance", result.Answer);
        Assert.Equal("/wallet", result.Links[0].Href);
    }
    [Fact]
    public async Task ConversationUnderstandsIntroLanguageAndTeamFollowUpsWithoutModels()
    {
        var guide = new AssistantFacade(NullLogger<AssistantFacade>.Instance);
        var hello = await guide.AskAsync(Founder, new(), "Hello!", null, "/", null, true, default);
        Assert.Contains("Hi!", hello.Answer);
        Assert.DoesNotContain(hello.Links, l => l.Href == "/tools");
        var about = await guide.AskAsync(Founder, new(), "RiseUp somporke bolo", hello.Topic, "/", hello.Language, true, default);
        Assert.Equal("bn", about.Language);
        Assert.Contains("প্ল্যাটফর্ম", about.Answer);
        var older = await guide.AskAsync(Founder, new(), "Wallet", null, "/", "bn-Latn", true, default);
        Assert.Contains("ব্যালেন্স", older.Answer);
        var team = await guide.AskAsync(Founder, new(), "Team", about.Topic, "/", about.Language, true, default);
        Assert.Contains("জন", team.Answer);
        Assert.Equal("/team#member-form", team.Links[0].Href);
        var access = await guide.AskAsync(Founder, new(), team.Suggestion!, team.Topic, "/team", team.Language, true, default);
        Assert.Contains("Selected groups only", access.Answer);
        var next = await guide.AskAsync(Founder, new(), "এরপর কী হবে?", team.Topic, "/team", team.Language, true, default);
        Assert.Contains("সম্মতি", next.Answer);
        Assert.False(next.Generated);
        var guest = await guide.AskAsync(Actor.Anonymous, new(), "What next?", team.Topic, "/team", "en", true, default);
        Assert.DoesNotContain(guest.Links, l => l.Href.StartsWith("/team", StringComparison.Ordinal));
        Assert.DoesNotContain("member", guest.Answer);
    }

    [Theory]
    [InlineData("What is RiseUp?", "en")]
    [InlineData("রাইজআপ সম্পর্কে বলুন", "bn")]
    [InlineData("RiseUp niye bolo", "bn")]
    public async Task NextStepsUseCurrentAccount(string question, string language)
    {
        var guide = new AssistantFacade(NullLogger<AssistantFacade>.Instance);
        var pending = await guide.AskAsync(Founder, new(), question, null, null, null, true, default);
        Assert.Equal(language, pending.Language);
        Assert.Equal("/verification", pending.Links[0].Href);
        var published = await guide.AskAsync(Founder, new(Published: true, Identity: VerificationStatus.Verified),
            pending.Suggestion!, pending.Topic, null, pending.Language, true, default);
        Assert.Contains(published.Links, l => l.Href == "/pitches");
        var investor = new Actor(2, "Investor", PrimaryRole.Investor, InvestorId: 1);
        var investorReply = await guide.AskAsync(investor, new(), question, null, null, null, true, default);
        Assert.Contains(investorReply.Links, l => l.Href == "/startups");
        Assert.DoesNotContain(investorReply.Links, l => l.Href == "/pitches");
    }

    [Fact]
    public async Task ModelChoosesAmongCheckedGuidesAndNeverWritesTheAnswer()
    {
        // Even a model that ignores its instructions can only point at a guide. Its words never reach the member.
        string? list = null;
        var reply = "2";
        var handler = new Handler(payload =>
        {
            if (payload.TryGetProperty("input", out var input))
                return new { data = input.EnumerateArray().Select((item, index) => Embedding(item.GetString()!, index)).ToArray() };
            list = payload.GetProperty("messages")[1].GetProperty("content").GetString();
            return Response(reply, "qwen3-instruct");
        });
        using var server = new LocalInference("test", handler);
        var assistant = new AssistantFacade(NullLogger<AssistantFacade>.Instance, new QwenGuide(server, new BgeEmbeddings(server)));
        const string question = "What should I enter for my trade licence?";
        var quick = await assistant.AskAsync(Founder, new(), question, null, null, null, true, default);
        Assert.Equal(0, handler.Count);
        Assert.True(quick.AutoExplain);
        Assert.Equal("trade", quick.Topic);
        Assert.Contains("issuer", quick.Answer);
        var answer = await assistant.AskAsync(Founder, new(), question, null, null, null, false, default);
        Assert.False(answer.Generated);
        Assert.Equal(quick.Answer, answer.Answer);
        Assert.Null(list);
        var chosen = await assistant.AskAsync(Founder, new(), question, null, null, null, false, default, choose: true);
        Assert.True(chosen.Generated);
        // The model reads sample questions and how the answer starts. The member gets the full checked answer.
        var shown = GuideCatalog.For(Founder, new()).First(g => g.Id == chosen.Topic);
        Assert.Contains("2. " + GuideCatalog.Describe(shown), list);
        Assert.Equal(shown.English, chosen.Answer);
        foreach (var bad in new[] { "0", "99", "Visit https://invalid.example", "Your credit is always refunded." })
        {
            reply = bad;
            var kept = await assistant.AskAsync(Founder, new(), question, null, null, null, false, default, choose: true);
            Assert.False(kept.Generated);
            Assert.Equal(quick.Answer, kept.Answer);
        }
        Assert.Equal("/profile-evidence", Assert.Single(answer.Links).Href);
        var next = await assistant.AskAsync(Founder, new(), "Then?", answer.Topic, null, null, true, default);
        Assert.Contains("Add proof", next.Answer);
        // Until the examples are loaded, an unfamiliar question gets no guess and the page asks again.
        var loading = new AssistantFacade(NullLogger<AssistantFacade>.Instance, new QwenGuide(server, new BgeEmbeddings(server)));
        var noMatch = await loading.AskAsync(Founder, new(), "Purple quartz behaves strangely today?", null, null, null, true, default);
        Assert.True(noMatch.AutoExplain);
        Assert.Empty(noMatch.Links);
        Assert.DoesNotContain("All tools", noMatch.Answer);
    }

    [Fact]
    public async Task PitchGuidanceIdentifiesTheRelevantAccountStep()
    {
        var guide = new AssistantFacade(NullLogger<AssistantFacade>.Instance);
        var blocked = await guide.AskAsync(Founder, new(Identity: VerificationStatus.Verified),
            "Why can't I send a pitch?", null, null, null, true, default);
        Assert.Equal("/settings#publication", blocked.Links[0].Href);
        var investor = new Actor(2, "Investor", PrimaryRole.Investor, InvestorId: 1);
        var pending = await guide.AskAsync(investor, new(Identity: VerificationStatus.Verified),
            "Why am I not receiving pitches?", null, null, null, true, default);
        Assert.Equal("/profile-evidence", pending.Links[0].Href);
        var receiving = await guide.AskAsync(investor, new(AffiliationVerified: true, IntakeConfigured: true, Receiving: true, Identity: VerificationStatus.Verified),
            "How do I receive pitches?", null, null, null, true, default);
        Assert.Equal("/requests", receiving.Links[0].Href);
        Assert.Contains("already on", receiving.Answer);
    }

    [Fact]
    public async Task PreparedVectorsSurviveARestartAndDamagedFilesAreIgnored()
    {
        var folder = Directory.CreateTempSubdirectory("riseup-ai-");
        try
        {
            var file = Path.Combine(folder.FullName, "embeddings.bin");
            var handler = new Handler(p => new { data = p.GetProperty("input").EnumerateArray().Select((x, i) => Embedding(x.GetString()!, i)).ToArray() });
            using var server = new LocalInference("test", handler);
            await new QwenGuide(server, new BgeEmbeddings(server, file)).PrepareAsync(["trade licence", "wallet"], default);
            Assert.Equal(1, handler.Count);
            Assert.DoesNotContain("wallet", await File.ReadAllTextAsync(file));
            await new QwenGuide(server, new BgeEmbeddings(server, file)).PrepareAsync(["trade licence", "wallet"], default);
            Assert.Equal(1, handler.Count);
            await File.WriteAllBytesAsync(file, (await File.ReadAllBytesAsync(file))[..500]);
            await new QwenGuide(server, new BgeEmbeddings(server, file)).PrepareAsync(["trade licence", "wallet"], default);
            Assert.Equal(2, handler.Count);
        }
        finally { folder.Delete(true); }
    }

    private static readonly WorkspaceChecks Ready = new(AffiliationVerified: true, IntakeConfigured: true, Receiving: true,
        Published: true, Identity: VerificationStatus.Verified, Funding: true);

    [Fact]
    public async Task FundingQuestionsReachTheRightStepForEachSide()
    {
        var guide = new AssistantFacade(NullLogger<AssistantFacade>.Instance);
        var investor = new Actor(2, "Investor", PrimaryRole.Investor, InvestorId: 1);
        Task<GuideReply> Ask(Actor actor, string question, string? topic = null) =>
            guide.AskAsync(actor, Ready, question, topic, "/", null, true, default);
        foreach (var actor in new[] { Founder, investor })
        {
            Assert.Equal("fund-proof", (await Ask(actor, "Where do I upload deposit evidence?")).Topic);
            Assert.Equal("fund-home", (await Ask(actor, "Where is my funding dashboard?")).Topic);
            Assert.Contains((await Ask(actor, "How do I download my investment statement?")).Links, l => l.Href == "/funding/statement");
            Assert.Contains((await Ask(actor, "How do I make a second installment?")).Links, l => l.Href == "/funding#agreements");
            // "What happens next?" walks through the steps in order.
            string[] steps = ["fund-home", "fund-offer", "fund-proof", "fund-confirm", "fund-statement"];
            for (var i = 0; i < steps.Length - 1; i++)
                Assert.Equal(steps[i + 1], (await Ask(actor, "What happens next?", steps[i])).Topic);
        }
        // Each side does a different part of the same step.
        Assert.Contains("Submit credit evidence", (await Ask(Founder, "Where do I upload deposit evidence?")).Answer);
        Assert.Contains("View bank instructions", (await Ask(investor, "Where do I upload deposit evidence?")).Answer);
        var pitches = await Ask(investor, "Ami pitch pacchi na keno?");
        Assert.Equal("intake", pitches.Topic);
        Assert.Contains(pitches.Links, l => l.Href == "/settings#investment-preferences");
        Assert.Contains(pitches.Answer, c => c is >= '\u0980' and <= '\u09ff');
    }

    [Fact]
    public void FundingGuidesFollowTheAccessRulesOfTheFundingPages()
    {
        bool Opens(Actor actor, WorkspaceChecks checks) =>
            GuideCatalog.For(actor, checks).Any(g => g.Id.StartsWith("fund-") || g.Links.Any(l => l.Href.StartsWith("/funding")));
        var team = new Actor(null, "Member", PrimaryRole.TeamMember, StartupId: 1, TeamAccountId: 1);
        Assert.True(Opens(Founder, Ready));
        Assert.True(Opens(new(2, "Investor", PrimaryRole.Investor, InvestorId: 1), Ready));
        Assert.True(Opens(new(3, "Finance", PrimaryRole.Admin, AdminRole.FinanceAdmin, MfaSatisfied: true), Ready));
        Assert.False(Opens(new(4, "Moderator", PrimaryRole.Admin, AdminRole.Moderator, MfaSatisfied: true), Ready));
        Assert.False(Opens(team, Ready));
        Assert.False(Opens(Actor.Anonymous, Ready));
        // The feature can be switched off, and then nobody is sent to a page that refuses them.
        Assert.False(Opens(Founder, Ready with { Funding = false }));
        // A team member is refused by these pages.
        string[] owned = ["/wallet", "/pitches", "/requests", "/team", "/settings", "/dashboard", "/library", "/discover", "/my-posts", "/verification"];
        Assert.DoesNotContain(GuideCatalog.For(team, Ready).SelectMany(g => g.Links), l => owned.Any(o => l.Href == o || l.Href.StartsWith(o + "#") || l.Href.StartsWith(o + "?")));
    }

    [Fact]
    public void EveryGuideHasExamplesAndBothLanguages()
    {
        Actor[] people = [Founder, new(2, "Investor", PrimaryRole.Investor, InvestorId: 1), new(null, "Member", PrimaryRole.TeamMember, StartupId: 1, TeamAccountId: 1),
            new(3, "Finance", PrimaryRole.Admin, AdminRole.FinanceAdmin, MfaSatisfied: true), new(4, "Reviewer", PrimaryRole.Admin, AdminRole.VerificationAdmin, MfaSatisfied: true), Actor.Anonymous];
        foreach (var person in people)
        {
            var guides = GuideCatalog.For(person, Ready).ToArray();
            Assert.Equal(guides.Length, guides.Select(g => g.Id).Distinct().Count());
            Assert.All(guides, g =>
            {
                Assert.True(GuideCatalog.Examples.ContainsKey(g.Id), g.Id);
                Assert.Contains(g.Bangla, c => c is >= '\u0980' and <= '\u09ff');
                Assert.DoesNotContain(g.English, c => c is >= '\u0980' and <= '\u09ff');
                Assert.True(g.Id.Length <= 32, "The page sends the topic back in at most 32 characters.");
            });
        }
    }

    [Fact]
    public void TokenFileIsReadAtStartupAndMissingModelsAreExplained()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "test\n");
            IConfiguration Settings(string path) => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["Ai:LocalModels"] = "true", ["Ai:LocalTokenFile"] = path }).Build();
            using var provider = new ServiceCollection().AddAi(Settings(file)).BuildServiceProvider();
            Assert.IsType<QwenGuard>(provider.GetRequiredService<IContentSafetyModel>());
            var error = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddAi(Settings(file + ".missing")));
            Assert.Contains("not running", error.Message);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void SessionKeyFromTheLauncherWinsOverASavedToken()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "this-session\n");
            string Token(string? path)
            {
                var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                    { ["Ai:LocalModels"] = "true", ["Ai:LocalToken"] = "saved-earlier", ["Ai:LocalTokenFile"] = path }).Build();
                using var provider = new ServiceCollection().AddAi(settings).BuildServiceProvider();
                var client = (HttpClient)typeof(LocalInference).GetField("client", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .GetValue(provider.GetRequiredService<LocalInference>())!;
                return client.DefaultRequestHeaders.Authorization!.Parameter!;
            }
            Assert.Equal("this-session", Token(file));
            Assert.Equal("saved-earlier", Token(null));
            // A saved token must not hide that the launcher has stopped.
            Assert.Contains("not running", Assert.Throws<InvalidOperationException>(() => Token(file + ".missing")).Message);
        }
        finally { File.Delete(file); }
    }
}

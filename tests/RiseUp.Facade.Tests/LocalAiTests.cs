using System.Net;
using System.Net.Http.Json;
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
    [InlineData("Ami kivabe investor ke pitch pathabo?", "/pitches", "likhun")]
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
        Assert.True(result.Generated);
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
        Assert.Equal("bn-Latn", about.Language);
        Assert.Contains("RiseUp holo", about.Answer);
        var team = await guide.AskAsync(Founder, new(), "Team", about.Topic, "/", about.Language, true, default);
        Assert.Contains("5 jon", team.Answer);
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
    [InlineData("RiseUp niye bolo", "bn-Latn")]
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
    public async Task ComplexQuestionReturnsImmediateGuideThenGroundedAnswer()
    {
        string? system = null;
        var handler = new Handler(payload =>
        {
            system = payload.GetProperty("messages")[0].GetProperty("content").GetString();
            return Response("Use the issuer and the dates on the licence. Attach proof only when requested.", "qwen3-instruct");
        });
        using var server = new LocalInference("test", handler);
        var assistant = new AssistantFacade(NullLogger<AssistantFacade>.Instance, new QwenGuide(server, new BgeEmbeddings(server)));
        const string question = "What should I enter for my trade licence?";
        var quick = await assistant.AskAsync(Founder, new(), question, null, null, null, true, default);
        Assert.True(quick.AutoExplain);
        Assert.Equal(0, handler.Count);
        Assert.Equal("trade", quick.Topic);
        Assert.Contains("issuer", quick.Answer);
        var answer = await assistant.AskAsync(Founder, new(), question, null, null, null, false, default);
        Assert.True(answer.Generated);
        Assert.Contains("licence number", system);
        Assert.Equal("/profile-evidence", Assert.Single(answer.Links).Href);
        var next = await assistant.AskAsync(Founder, new(), "Then?", answer.Topic, null, null, true, default);
        Assert.Contains("Add proof", next.Answer);
        var noMatch = await assistant.AskAsync(Founder, new(), "How does this unfamiliar thing work?", null, null, null, true, default);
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
}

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
        var reply = await assistant.AskAsync(Founder, new(), question, null, null, false, default);
        Assert.False(reply.Generated);
        Assert.Contains(phrase, reply.Answer);
        Assert.Contains(reply.Links, l => l.Href == path);
        var follow = await assistant.AskAsync(Founder, new(), "What next?", reply.Topic, "/tools", true, default);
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
        var result = await facade.AskAsync(Founder, new(), "Balance", null, null, false, default);
        Assert.True(result.Generated);
        Assert.Equal("/wallet", result.Links[0].Href);
    }
}

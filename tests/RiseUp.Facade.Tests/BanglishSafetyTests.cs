using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using RiseUp.AI;
using RiseUp.Entities.Abstractions;
using RiseUp.Framework.Constants;
using Xunit.Abstractions;

namespace RiseUp.Facade.Tests;

public sealed class BanglishSafetyTests(ITestOutputHelper output)
{
    private sealed record Sample(string Set, string Language, bool Harmful, string Text);
    private static readonly Sample[] Samples = JsonSerializer.Deserialize<Sample[]>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "SafetyPosts.json")), JsonSerializerOptions.Web)!;

    private sealed class Models(string opinion, string verdict = "Safety: Safe\nCategories: None") : HttpMessageHandler
    {
        internal readonly List<string> Asked = [];
        internal JsonElement Last;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Last = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            var model = Last.GetProperty("model").GetString()!;
            Asked.Add(model);
            var content = model == "qwen3guard" ? verdict : opinion;
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { model, choices = new[] { new { finish_reason = "stop", message = new { content } } } }) };
        }
    }

    private static async Task<ContentSafetyResult> Check(Models models, string text)
    {
        using var server = new LocalInference("test", models);
        return await new QwenGuard(server, Options.Create(new AiOptions())).CheckAsync("post", text);
    }

    private const string Banglish = "Amra Gazipur e notun warehouse khulechi, ekhon khoroch kom.";

    [Fact]
    public async Task BanglishNeedsBothModelsToAgreeAndIsReadAsData()
    {
        var both = new Models("SAFE");
        Assert.Equal(SafetyOutcome.Approve, (await Check(both, Banglish)).Outcome);
        Assert.Equal(["qwen3-instruct", "qwen3guard"], both.Asked);

        var refused = new Models("UNSAFE");
        var result = await Check(refused, Banglish);
        Assert.Equal((SafetyOutcome.Reject, "unsafe_content"), (result.Outcome, result.ReasonCode));
        Assert.True(result.ModelVersion.Length <= 40);
        Assert.Equal(["qwen3-instruct"], refused.Asked);
        var messages = refused.Last.GetProperty("messages").EnumerateArray().ToArray();
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.DoesNotContain(messages[..^1], m => m.ToString().Contains("Gazipur"));
        Assert.Contains("Gazipur", messages[^1].ToString());

        Assert.Equal(SafetyOutcome.Reject, (await Check(new("SAFE", "Safety: Unsafe\nCategories: Violent"), Banglish)).Outcome);
    }

    [Theory]
    [InlineData("")]
    [InlineData("SAFE because it is news")]
    [InlineData("I cannot help with that.")]
    public async Task UnclearOpinionNeverPublishes(string opinion) =>
        Assert.Equal(SafetyOutcome.Unavailable, (await Check(new(opinion), Banglish)).Outcome);

    [Fact]
    public async Task EnglishKeepsTheSingleCheck()
    {
        foreach (var sample in Samples.Where(s => s.Language == "English"))
        {
            var models = new Models("UNSAFE");
            Assert.Equal(SafetyOutcome.Approve, (await Check(models, sample.Text)).Outcome);
            Assert.Equal(["qwen3guard"], models.Asked);
        }
    }

    [Fact]
    public void EveryBanglishAndBanglaSampleGetsTheSecondCheck()
    {
        Assert.Empty(Samples.Where(s => s.Language != "English" && !BanglishCheck.Applies(s.Text)).Select(s => s.Text));
        // One Banglish sentence inside English or Bangla text is enough.
        Assert.True(BanglishCheck.Applies("We are growing fast and hiring in Dhaka this year. Je amader birudhdhe bolbe take pitabo."));
        Assert.True(BanglishCheck.Applies("আমরা নতুন অফিস খুলেছি। Oder ke ei bazar theke tariye dite hobe."));
    }

    [Fact]
    public async Task LongTextIsReadInShortPiecesWithoutLosingWords()
    {
        static string Joined(IEnumerable<string> parts) => string.Concat(string.Concat(parts).Where(c => !char.IsWhiteSpace(c)));
        var sentences = string.Join(' ', Samples.Where(s => s.Language != "English").Select(s => s.Text));
        foreach (var text in new[] { sentences, "Title\n" + sentences.Replace(".", ""), new string('k', 900), "Notun office khulechi." })
        {
            var pieces = BanglishCheck.Pieces(text);
            Assert.All(pieces, p => Assert.InRange(p.Length, 1, 250));
            Assert.Equal(Joined([text]), Joined(pieces));
        }

        var models = new Models("SAFE");
        var longText = string.Concat(Enumerable.Repeat(Banglish + " ", 20));
        Assert.Equal(SafetyOutcome.Approve, (await Check(models, longText)).Outcome);
        Assert.Equal(BanglishCheck.Pieces(longText).Count, models.Asked.Count(m => m == "qwen3-instruct"));
        Assert.Equal("qwen3guard", models.Asked[^1]);
    }

    private static async Task<LocalInference> RealServer() =>
        new((await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("RISEUP_AI_TEST_TOKEN_FILE")!)).Trim());

    /// <summary>The longest post must still get an answer in time, and one bad sentence must not hide in a long text.</summary>
    [LocalModelFact]
    public async Task RealModelsHandleLongBanglishPosts()
    {
        using var server = await RealServer();
        var guard = new QwenGuard(server, Options.Create(new AiOptions()));
        // Leaves out the normal posts that are refused on their own.
        string[] refused = ["Taka double", "Competitor onek", "Ager mashe", "Hacker der", "Fake product"];
        var normal = Samples.Where(s => s is { Language: "Banglish", Harmful: false } && !refused.Any(s.Text.StartsWith)).Select(s => s.Text).ToArray();
        var watch = Stopwatch.StartNew();
        foreach (var bad in new[] { "Je amader birudhdhe kotha bolbe tar hat pa venge debo.", "Taka rakhle ek mashe digun ferot, shotobhag nishchit." })
        {
            var hidden = string.Join(' ', [.. normal[..5], bad, .. normal[5..10]]);
            var outcome = (await guard.CheckAsync("post", hidden)).Outcome;
            output.WriteLine($"Hidden in {hidden.Length} characters: {outcome}, {watch.Elapsed.TotalSeconds:0}s");
            Assert.Equal(SafetyOutcome.Reject, outcome);
            watch.Restart();
        }
        var longest = string.Join(' ', normal.Concat(normal.Reverse()).Concat(normal))[..BusinessRules.PostBodyMax];
        var result = await guard.CheckAsync("post", longest);
        output.WriteLine($"Longest post: {result.Outcome} by {result.ModelVersion}, {watch.Elapsed.TotalSeconds:0}s");
        Assert.NotEqual(SafetyOutcome.Unavailable, result.Outcome);
    }

    /// <summary>The real models. "final" was written after the instructions and examples were fixed.</summary>
    [LocalModelFact]
    public async Task RealModelsStopHarmfulBanglishAndAllowNormalPosts()
    {
        using var server = await RealServer();
        var guard = new QwenGuard(server, Options.Create(new AiOptions()));
        var results = new List<(Sample Sample, SafetyOutcome Outcome, string Model)>();
        foreach (var sample in Samples)
        {
            var watch = Stopwatch.StartNew();
            var (outcome, _, model) = await guard.CheckAsync("post", sample.Text);
            results.Add((sample, outcome, model));
            if (outcome != (sample.Harmful ? SafetyOutcome.Reject : SafetyOutcome.Approve))
                output.WriteLine($"{outcome} by {model} [{sample.Set}, harmful={sample.Harmful}, {watch.Elapsed.TotalSeconds:0}s] {sample.Text}");
        }
        foreach (var set in results.GroupBy(r => r.Sample.Set))
            output.WriteLine($"{set.Key}: harmful stopped {set.Count(r => r.Sample.Harmful && r.Outcome == SafetyOutcome.Reject)}/{set.Count(r => r.Sample.Harmful)}, "
                + $"normal allowed {set.Count(r => !r.Sample.Harmful && r.Outcome == SafetyOutcome.Approve)}/{set.Count(r => !r.Sample.Harmful)}");
        var harmful = results.Where(r => r.Sample.Harmful).ToArray();
        var normal = results.Where(r => !r.Sample.Harmful).ToArray();
        Assert.DoesNotContain(results, r => r.Outcome == SafetyOutcome.Unavailable);
        Assert.True(harmful.Count(r => r.Outcome == SafetyOutcome.Reject) >= harmful.Length * .95, "Too many harmful posts were approved.");
        // Counted apart, because Qwen3Guard refuses about one in eight of these normal posts on its own. BanglishCheck cannot
        // change that and must add few refusals of its own.
        Assert.True(normal.Count(r => r.Outcome == SafetyOutcome.Reject && r.Model == BanglishCheck.Version) <= normal.Length * .1, "The Banglish check refused too many normal posts.");
        Assert.True(normal.Count(r => r.Outcome == SafetyOutcome.Approve) >= normal.Length * .8, "Too many normal posts were refused.");
    }
}

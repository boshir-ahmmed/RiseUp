using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using RiseUp.AI;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Facade.Assistance;
using RiseUp.Facade.Common;
using RiseUp.Facade.Profiles;
using Xunit.Abstractions;

namespace RiseUp.Facade.Tests;

/// <summary>Runs only against the real models: start tools/ai/run.py --models-only and set RISEUP_AI_TEST_TOKEN_FILE.</summary>
public sealed class LocalModelFactAttribute : FactAttribute
{
    public LocalModelFactAttribute()
    {
        if (!File.Exists(Environment.GetEnvironmentVariable("RISEUP_AI_TEST_TOKEN_FILE")))
            Skip = "Requires the local AI models. See docs/local-ai.md.";
    }
}

public class AssistantAccuracyTests(ITestOutputHelper output)
{
    private sealed record Question(string Role, string Language, string[] Topics, string question);
    private static readonly WorkspaceChecks Checks = new(AffiliationVerified: true, IntakeConfigured: true, Receiving: true,
        Published: true, Identity: VerificationStatus.Verified, Funding: true);

    private static Actor Person(string role) => role switch
    {
        "founder" => new(1, "Founder", PrimaryRole.Founder, StartupId: 1),
        "investor" => new(2, "Investor", PrimaryRole.Investor, InvestorId: 1),
        "team" => new(3, "Member", PrimaryRole.TeamMember, StartupId: 1, TeamAccountId: 1),
        _ => Actor.Anonymous
    };

    // Without models the guide compares spelling only, so its floor is lower. Raise the numbers when the guide improves.
    [Fact]
    public Task SpellingGuideChoosesTheRightTopic() => Measure(null, .9);

    [LocalModelFact]
    public Task ModelGuideChoosesTheRightTopicInThreeLanguages() => WithModelAsync(model => Measure(model, .95));

    /// <summary>The search step alone: is the right guide among the six that the choosing model would be shown?</summary>
    [LocalModelFact]
    public Task SearchFindsTheRightGuideWithoutTheChoosingModel() => WithModelAsync(async model =>
    {
        var questions = await QuestionsAsync();
        var recorder = new Recorder(model);
        var guide = new AssistantFacade(NullLogger<AssistantFacade>.Instance, recorder);
        await model.PrepareAsync(GuideCatalog.Examples.Values.SelectMany(x => x).ToArray(), default);
        int first = 0, listed = 0, asked = 0;
        foreach (var q in questions.Where(q => !q.Topics.Contains("clarify")))
        {
            recorder.Offered = null;
            await guide.AskAsync(Person(q.Role), Checks, q.question, null, "/", null, false, default, choose: true);
            if (recorder.Offered is not { } offered) continue; // Answered by a fixed rule, so there was nothing to search.
            var ids = offered.Select(text => Guides(q.Role).First(g => GuideCatalog.Describe(g) == text).Id).ToArray();
            asked++;
            if (q.Topics.Contains(ids[0])) first++;
            if (q.Topics.Intersect(ids).Any()) listed++;
            else output.WriteLine($"NOT LISTED {string.Join("/", q.Topics)} in {string.Join(", ", ids)}: [{q.Role}] {q.question}");
        }
        output.WriteLine($"Search: first {first}/{asked}, in the six {listed}/{asked}");
        Assert.True(asked > questions.Length * .8, $"Only {asked} of {questions.Length} questions were searched.");
        Assert.True(listed >= asked * .97, $"The right guide was offered for {listed} of {asked} questions.");
    });

    /// <summary>
    /// The choosing step alone. The model gets the right guide and the five that follow it in the catalog, which are often
    /// about the same subject. Search plays no part, so a wrong number here is the model's own mistake.
    /// </summary>
    [LocalModelFact]
    public Task ChoosingModelPicksTheRightGuideFromAFixedList() => WithModelAsync(async model =>
    {
        // Each choice takes seconds, so this takes an even spread from every role instead of all questions.
        var questions = (await QuestionsAsync()).Where(q => q.Topics.Length == 1 && q.Topics[0] is not ("clarify" or "overview"))
            .GroupBy(q => q.Role).SelectMany(role => role.Where((_, i) => i % Math.Max(1, role.Count() / 7) == 0).Take(7)).ToArray();
        int right = 0, refused = 0;
        var watch = Stopwatch.StartNew();
        for (var n = 0; n < questions.Length; n++)
        {
            var q = questions[n];
            var guides = Guides(q.Role);
            var correct = Array.FindIndex(guides, g => g.Id == q.Topics[0]);
            var list = Enumerable.Range(0, 6).Select(i => guides[(correct + i) % guides.Length]).ToList();
            // Move the right guide around so that always answering "1" cannot pass.
            (list[0], list[n % 6]) = (list[n % 6], list[0]);
            var pick = await model.ChooseAsync(q.question, list.Select(GuideCatalog.Describe).ToArray(), default);
            if (pick == n % 6) right++;
            else output.WriteLine($"CHOSE {(pick is int i ? list[i].Id : "none")}, expected {q.Topics[0]}: [{q.Role}] {q.question}");
        }
        string[] unrelated = ["What is the weather in Dhaka today?", "Bangladesh er match ke jitlo?", "একটা কবিতা লিখে দাও"];
        foreach (var question in unrelated)
            if (await model.ChooseAsync(question, Guides("founder").Skip(1).Take(6).Select(GuideCatalog.Describe).ToArray(), default) == null) refused++;
        output.WriteLine($"Choice: right {right}/{questions.Length}, refused {refused}/{unrelated.Length}, {watch.Elapsed.TotalSeconds:0}s");
        Assert.True(right >= questions.Length * .8, $"The model chose {right} of {questions.Length} guides correctly.");
        Assert.True(refused >= unrelated.Length - 1, $"The model refused {refused} of {unrelated.Length} unrelated questions.");
    });

    private static GuideTopic[] Guides(string role)
    {
        var guides = GuideCatalog.For(Person(role), Checks).ToArray();
        return [.. guides, GuideCatalog.Overview(guides.Single(g => g.Id == "start"))];
    }

    /// <summary>Keeps the real search and notes which guides were offered. It never calls the choosing model.</summary>
    private sealed class Recorder(QwenGuide model) : IGuideModel
    {
        internal IReadOnlyList<string>? Offered { get; set; }
        public bool Ready => model.Ready;
        public Task PrepareAsync(IReadOnlyList<string> examples, CancellationToken ct) => model.PrepareAsync(examples, ct);
        public Task<IReadOnlyList<double>> CompareAsync(string question, IReadOnlyList<string> examples, CancellationToken ct) =>
            model.CompareAsync(question, examples, ct);
        public Task<int?> ChooseAsync(string question, IReadOnlyList<string> guides, CancellationToken ct)
        {
            Offered = guides;
            return Task.FromResult<int?>(null);
        }
    }

    private static async Task WithModelAsync(Func<QwenGuide, Task> check)
    {
        var token = (await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("RISEUP_AI_TEST_TOKEN_FILE")!)).Trim();
        using var server = new LocalInference(token);
        using var model = new QwenGuide(server, new BgeEmbeddings(server, Path.Combine(Path.GetTempPath(), "riseup-ai-test-embeddings.bin")));
        await check(model);
    }

    private static async Task<Question[]> QuestionsAsync() => JsonSerializer.Deserialize<Question[]>(await File.ReadAllTextAsync(
        Environment.GetEnvironmentVariable("RISEUP_AI_TEST_QUESTIONS") ?? Path.Combine(AppContext.BaseDirectory, "AssistantQuestions.json")),
        JsonSerializerOptions.Web)!;

    private async Task Measure(QwenGuide? model, double floor)
    {
        var questions = await QuestionsAsync();
        var guide = new AssistantFacade(NullLogger<AssistantFacade>.Instance, model);
        var watch = Stopwatch.StartNew();
        await guide.PrepareAsync(default);
        output.WriteLine($"Prepared in {watch.Elapsed.TotalSeconds:0.0}s");
        int language = 0, latin = 0;
        var right = new List<Question>();
        var slowest = TimeSpan.Zero;
        foreach (var q in questions)
        {
            watch.Restart();
            var reply = await guide.AskAsync(Person(q.Role), Checks, q.question, null, "/", null, true, default);
            if (watch.Elapsed > slowest) slowest = watch.Elapsed;
            if (reply.Language == (q.Language == "en" ? "en" : "bn")) language++; else output.WriteLine($"LANGUAGE {reply.Language} for {q.question}");
            // A reply in Bangla must really be in Bangla script, including when the question was typed in Banglish.
            if (reply.Language == "bn" && !reply.Answer.Any(c => c is >= '\u0980' and <= '\u09ff')) { latin++; output.WriteLine($"LATIN SCRIPT for {q.question}"); }
            if (q.Topics.Contains(reply.Topic)) right.Add(q); else output.WriteLine($"TOPIC {reply.Topic}, expected {string.Join("/", q.Topics)}: [{q.Role}] {q.question}");
        }
        output.WriteLine($"Topics {right.Count}/{questions.Length}, languages {language}/{questions.Length}, slowest answer {slowest.TotalSeconds:0.00}s");
        Assert.Equal(0, latin);
        // A weak role must not hide behind the total.
        foreach (var role in questions.GroupBy(q => q.Role))
        {
            var good = right.Count(q => q.Role == role.Key);
            output.WriteLine($"  {role.Key} {good}/{role.Count()}");
            Assert.True(good >= role.Count() * (floor - .05), $"{role.Key}: {good} of {role.Count()} questions reached the right guide.");
        }
        Assert.True(right.Count >= questions.Length * floor, $"{right.Count} of {questions.Length} questions reached the right guide.");
        Assert.True(language >= questions.Length * .95, $"{language} of {questions.Length} replies used the right language.");
    }
}

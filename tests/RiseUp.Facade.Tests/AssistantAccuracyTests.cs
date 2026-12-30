using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using RiseUp.AI;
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
        Published: true, Identity: VerificationStatus.Verified);

    private static Actor Person(string role) => role switch
    {
        "founder" => new(1, "Founder", PrimaryRole.Founder, StartupId: 1),
        "investor" => new(2, "Investor", PrimaryRole.Investor, InvestorId: 1),
        "team" => new(3, "Member", PrimaryRole.TeamMember, StartupId: 1, TeamAccountId: 1),
        _ => Actor.Anonymous
    };

    // Without models the guide compares spelling only, so its floor is lower. Raise both numbers when the guide improves.
    [Fact]
    public Task SpellingGuideChoosesTheRightTopic() => Measure(null, .9);

    [LocalModelFact]
    public async Task ModelGuideChoosesTheRightTopicInThreeLanguages()
    {
        var token = (await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("RISEUP_AI_TEST_TOKEN_FILE")!)).Trim();
        using var server = new LocalInference(token);
        await Measure(new QwenGuide(server, new BgeEmbeddings(server)), .95);
    }

    private async Task Measure(QwenGuide? model, double floor)
    {
        var file = Environment.GetEnvironmentVariable("RISEUP_AI_TEST_QUESTIONS") ?? Path.Combine(AppContext.BaseDirectory, "AssistantQuestions.json");
        var questions = JsonSerializer.Deserialize<Question[]>(await File.ReadAllTextAsync(file), JsonSerializerOptions.Web)!;
        var guide = new AssistantFacade(NullLogger<AssistantFacade>.Instance, model);
        var watch = Stopwatch.StartNew();
        await guide.PrepareAsync(default);
        output.WriteLine($"Prepared in {watch.Elapsed.TotalSeconds:0.0}s");
        int right = 0, language = 0;
        var slowest = TimeSpan.Zero;
        foreach (var q in questions)
        {
            watch.Restart();
            var reply = await guide.AskAsync(Person(q.Role), Checks, q.question, null, "/", null, true, default);
            if (watch.Elapsed > slowest) slowest = watch.Elapsed;
            if (reply.Language == q.Language) language++; else output.WriteLine($"LANGUAGE {reply.Language} for {q.question}");
            if (q.Topics.Contains(reply.Topic)) right++; else output.WriteLine($"TOPIC {reply.Topic}, expected {string.Join("/", q.Topics)}: [{q.Role}] {q.question}");
        }
        output.WriteLine($"Topics {right}/{questions.Length}, languages {language}/{questions.Length}, slowest answer {slowest.TotalSeconds:0.00}s");
        Assert.True(right >= questions.Length * floor, $"{right} of {questions.Length} questions reached the right guide.");
        Assert.True(language >= questions.Length * .95, $"{language} of {questions.Length} replies used the right language.");
    }
}

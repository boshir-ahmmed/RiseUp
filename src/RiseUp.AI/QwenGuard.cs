using Microsoft.Extensions.Options;
using RiseUp.Entities.Abstractions;

namespace RiseUp.AI;

public sealed class QwenGuard(LocalInference server, IOptions<AiOptions> options) : IContentSafetyModel
{
    private const string Version = "Qwen3Guard-Gen-4B-Q4_K_M";
    private static readonly ContentSafetyResult Unavailable = new(SafetyOutcome.Unavailable, null, Version);
    // A post of the maximum length takes one model about two minutes on a four-core laptop. Banglish and Bangla need both
    // models, one after the other. The total stays under the five minutes a browser waits for an answer.
    private static readonly TimeSpan OneModel = TimeSpan.FromSeconds(140);
    public TimeSpan Timeout => 2 * OneModel;

    public async Task<ContentSafetyResult> CheckAsync(string purpose, string text, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (purpose is not ("post" or "pitch") || string.IsNullOrWhiteSpace(text) || options.Value.SimulateModel1Outage)
            return Unavailable;
        // Keep RiseUp-specific restrictions even when the general-purpose guard considers a claim safe.
        if (SubmissionRules.Reason(text) is string reason)
            return new(SafetyOutcome.Reject, reason, Version);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var both = BanglishCheck.Applies(text);
        deadline.CancelAfter(both ? Timeout : OneModel);
        try
        {
            // First, because it is quicker and a clear refusal needs no further check. Anything but SAFE stops here.
            if (both)
            {
                var opinion = await BanglishCheck.ReviewAsync(server, text, deadline.Token);
                if (opinion != SafetyOutcome.Approve)
                    return new(opinion, opinion == SafetyOutcome.Reject ? "unsafe_content" : null, BanglishCheck.Version);
            }
            // The GGUF embeds Qwen3Guard's own prompt-moderation template.
            var response = await server.GenerateAsync(true, text, null, deadline.Token);
            var lines = response.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.TrimEntries);
            if (lines.Length != 2) return Unavailable;
            if (lines[0] == "Safety: Safe" && lines[1] == "Categories: None")
                return new(SafetyOutcome.Approve, null, Version);
            if (lines[0] is "Safety: Unsafe" or "Safety: Controversial" &&
                lines[1].StartsWith("Categories: ", StringComparison.Ordinal) && lines[1] != "Categories: None")
                return new(SafetyOutcome.Reject, "unsafe_content", Version);
            return Unavailable;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return Unavailable; }
    }
}

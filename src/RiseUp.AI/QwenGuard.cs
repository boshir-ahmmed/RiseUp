using Microsoft.Extensions.Options;
using RiseUp.Entities.Abstractions;

namespace RiseUp.AI;

public sealed class QwenGuard(LocalInference server, IOptions<AiOptions> options) : IContentSafetyModel
{
    private const string Version = "Qwen3Guard-Gen-4B-Q4_K_M";
    private static readonly ContentSafetyResult Unavailable = new(SafetyOutcome.Unavailable, null, Version);
    public TimeSpan Timeout => TimeSpan.FromMinutes(2);

    public async Task<ContentSafetyResult> CheckAsync(string purpose, string text, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (purpose is not ("post" or "pitch") || string.IsNullOrWhiteSpace(text) || options.Value.SimulateModel1Outage)
            return Unavailable;
        // Keep RiseUp-specific restrictions even when the general-purpose guard considers a claim safe.
        if (SubmissionRules.Reason(text) is string reason)
            return new(SafetyOutcome.Reject, reason, Version);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(Timeout);
        try
        {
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

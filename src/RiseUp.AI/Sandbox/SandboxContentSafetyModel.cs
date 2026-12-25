using Microsoft.Extensions.Options;
using RiseUp.Entities.Abstractions;

namespace RiseUp.AI.Sandbox;

/// <summary>
/// DEMO/SANDBOX AI Model 1. Returns an explicit validated Approve/Reject decision for posts and pitches.
/// </summary>
public sealed class SandboxContentSafetyModel(IOptions<AiOptions> options) : IContentSafetyModel
{
    public const string Version = "m1-sandbox-2026.11";

    public Task<ContentSafetyResult> CheckAsync(string purpose, string text, CancellationToken ct = default)
    {
        if (options.Value.SimulateModel1Outage)
            return Task.FromResult(new ContentSafetyResult(SafetyOutcome.Unavailable, null, Version));
        if (SubmissionRules.Reason(text) is string reason)
            return Task.FromResult(new ContentSafetyResult(SafetyOutcome.Reject, reason, Version));
        return Task.FromResult(new ContentSafetyResult(SafetyOutcome.Approve, null, Version));
    }
}

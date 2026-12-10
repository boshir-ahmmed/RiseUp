using RiseUp.Entities.Abstractions;

namespace RiseUp.AI;

/// <summary>No approved production provider is installed: never publish on an assumed approval.</summary>
public sealed class UnavailableContentSafetyModel : IContentSafetyModel
{
    public Task<ContentSafetyResult> CheckAsync(string purpose, string text, CancellationToken ct = default) =>
        Task.FromResult(new ContentSafetyResult(SafetyOutcome.Unavailable, "provider_not_configured", "disabled"));
}

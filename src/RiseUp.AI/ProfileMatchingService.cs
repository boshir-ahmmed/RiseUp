using RiseUp.Entities.Common;
using Microsoft.Extensions.Options;
using RiseUp.Entities.Abstractions;

namespace RiseUp.AI;

/// <summary>
/// Deterministic profile matching over permission-filtered fields. This is not an AI model.
/// Development can simulate an outage to exercise the Facade fallback.
/// </summary>
public sealed class ProfileMatchingService(IOptions<AiOptions> options) : IAiMatchingService
{
    public Task<IReadOnlyList<MatchScore>> RankAsync(MatchProfile subject, IReadOnlyList<MatchProfile> candidates, CancellationToken ct = default)
    {
        if (options.Value.SimulateModel2Outage) throw new TimeoutException("AI Model 2 unavailable (simulated).");
        var subjectWords = Words(subject.PublicText);
        IReadOnlyList<MatchScore> result = candidates.Select(c =>
        {
            var reasons = new List<string>();
            var score = 0;
            var sectors = subject.Industries.Intersect(c.Industries, StringComparer.OrdinalIgnoreCase).ToList();
            if (subject.AnyIndustry || c.AnyIndustry) { score += 40; reasons.Add("Open to any industry"); }
            else if (sectors.Count > 0) { score += 40; reasons.Add($"Sector overlap: {string.Join(", ", sectors)}"); }
            var stages = subject.Stages.Intersect(c.Stages).ToList();
            if (subject.AnyStage || c.AnyStage) { score += 30; reasons.Add("Open to any stage"); }
            else if (stages.Count > 0) { score += 30; reasons.Add($"Stage fit: {string.Join(", ", stages.Select(s => s.Label()))}"); }
            var shared = subjectWords.Intersect(Words(c.PublicText)).Take(3).ToList();
            if (shared.Count > 0) { score += 5 * shared.Count; reasons.Add($"Related themes: {string.Join(", ", shared)}"); }
            return new MatchScore(c.Id, Math.Min(98, score), reasons);
        }).OrderByDescending(s => s.Score).ToList();
        return Task.FromResult(result);
    }

    private static HashSet<string> Words(string? text) =>
        (text ?? string.Empty).ToLowerInvariant().Split([' ', ',', '.', '-', '/'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 5).ToHashSet();
}

using RiseUp.Entities.Common;
using Microsoft.Extensions.Options;
using RiseUp.Entities.Abstractions;

namespace RiseUp.AI;

/// <summary>
/// Structured fit with optional BGE-M3 semantic similarity over permission-filtered text.
/// Development can simulate an outage to exercise the Facade fallback.
/// </summary>
public sealed class ProfileMatchingService(IOptions<AiOptions> options, BgeEmbeddings? embeddings = null) : IAiMatchingService
{
    public async Task<IReadOnlyList<MatchScore>> RankAsync(MatchProfile subject, IReadOnlyList<MatchProfile> candidates, CancellationToken ct = default)
    {
        if (options.Value.SimulateModel2Outage) throw new TimeoutException("AI Model 2 unavailable (simulated).");
        ct.ThrowIfCancellationRequested();
        var vectors = embeddings == null ? null : await embeddings.EncodeAsync(
            candidates.Prepend(subject).Select(Describe).ToArray(), true, ct);
        var subjectWords = Words(subject.PublicText);
        IReadOnlyList<MatchScore> result = candidates.Select((c, i) =>
        {
            var reasons = new List<string>();
            var score = 0;
            var sectors = subject.Industries.Intersect(c.Industries, StringComparer.OrdinalIgnoreCase).ToList();
            if (subject.AnyIndustry || c.AnyIndustry) { score += 40; reasons.Add("Open to any industry"); }
            else if (sectors.Count > 0) { score += 40; reasons.Add($"Sector overlap: {string.Join(", ", sectors)}"); }
            var stages = subject.Stages.Intersect(c.Stages).ToList();
            if (subject.AnyStage || c.AnyStage) { score += 30; reasons.Add("Open to any stage"); }
            else if (stages.Count > 0) { score += 30; reasons.Add($"Stage fit: {string.Join(", ", stages.Select(s => s.Label()))}"); }
            if (vectors != null)
            {
                var similarity = BgeEmbeddings.Similarity(vectors[0], vectors[i + 1]);
                score += (int)Math.Round(28 * Math.Max(0, similarity));
                if (similarity >= .6) reasons.Add("Similar profile themes");
            }
            var shared = subjectWords.Intersect(Words(c.PublicText)).Take(3).ToList();
            if (shared.Count > 0)
            {
                if (vectors == null) score += 5 * shared.Count;
                reasons.Add($"Related themes: {string.Join(", ", shared)}");
            }
            return new MatchScore(c.Id, Math.Min(98, score), reasons);
        }).OrderByDescending(s => s.Score).ToList();
        return result;
    }

    private static string Describe(MatchProfile p) =>
        $"Industries: {string.Join(", ", p.Industries)}. Stages: {string.Join(", ", p.Stages)}. {p.PublicText}";

    private static HashSet<string> Words(string? text) =>
        (text ?? string.Empty).ToLowerInvariant().Split([' ', ',', '.', '-', '/'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 5).ToHashSet();
}

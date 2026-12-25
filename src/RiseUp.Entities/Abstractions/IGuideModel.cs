namespace RiseUp.Entities.Abstractions;

/// <summary>The model only sees help text. The application owns role checks and destinations.</summary>
public interface IGuideModel
{
    Task<int?> FindAsync(string question, IReadOnlyList<string> topics, CancellationToken ct);
    Task<string?> ExplainAsync(string question, string language, string guidance, CancellationToken ct);
}

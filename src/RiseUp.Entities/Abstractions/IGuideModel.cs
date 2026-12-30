namespace RiseUp.Entities.Abstractions;

/// <summary>Finds the guide that answers a question. The application owns the answers, role checks and destinations.</summary>
public interface IGuideModel
{
    /// <summary>True once the example questions are in memory, so a comparison takes a fraction of a second.</summary>
    bool Ready { get; }
    Task PrepareAsync(IReadOnlyList<string> examples, CancellationToken ct);
    /// <summary>Cosine similarity of the question to each example, in the same order.</summary>
    Task<IReadOnlyList<double>> CompareAsync(string question, IReadOnlyList<string> examples, CancellationToken ct);
    /// <summary>Index of the guide that answers the question, or null when none does. The model never writes the answer.</summary>
    Task<int?> ChooseAsync(string question, IReadOnlyList<string> guides, CancellationToken ct);
}

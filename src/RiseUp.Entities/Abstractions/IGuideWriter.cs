namespace RiseUp.Entities.Abstractions;

/// <summary>Writes an answer from the guides it is given. The application owns the guides, role checks and destinations.</summary>
public interface IGuideWriter
{
    /// <summary>Null when no answer could be written, so the caller shows the prepared guide instead.</summary>
    Task<WrittenGuide?> WriteAsync(GuideQuestion question, CancellationToken ct);
}

public sealed record GuideSource(string Id, string Text);
public sealed record GuideExchange(string Question, string Answer);

/// <summary>Viewer only counts daily use. It never leaves the server.</summary>
public sealed record GuideQuestion(string? Viewer, string Question, bool Bangla, IReadOnlyList<GuideSource> Guides,
    IReadOnlyList<string> Facts, IReadOnlyList<GuideExchange> History, string? CurrentGuide = null);

/// <summary>Guides holds the ids the answer relies on. Found is false when the guides do not cover the question.</summary>
public sealed record WrittenGuide(string Answer, IReadOnlyList<string> Guides, bool Found);

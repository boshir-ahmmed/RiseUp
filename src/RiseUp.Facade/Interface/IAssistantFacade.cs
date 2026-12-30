using RiseUp.Facade.Common;
using RiseUp.Facade.Profiles;

namespace RiseUp.Facade.Assistance;

public sealed record GuideLink(string Label, string Href);
/// <summary>
/// Answer is always text a person wrote and checked. Generated means the language model chose which guide to show.
/// </summary>
public sealed record GuideReply(string Answer, string Topic, IReadOnlyList<GuideLink> Links, bool Generated, bool CanExplain,
    string Language, bool AutoExplain = false, string? Suggestion = null);
public interface IAssistantFacade
{
    Task<GuideReply> AskAsync(Actor actor, WorkspaceChecks checks, string question, string? topic, string? page, string? language, bool quick, CancellationToken ct, bool choose = false);
    /// <summary>Load the example questions and prompt before the first visitor asks something.</summary>
    Task PrepareAsync(CancellationToken ct);
}

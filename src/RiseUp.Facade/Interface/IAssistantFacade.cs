using RiseUp.Facade.Common;
using RiseUp.Facade.Profiles;

namespace RiseUp.Facade.Assistance;

public sealed record GuideLink(string Label, string Href);
public sealed record GuideReply(string Answer, string Topic, IReadOnlyList<GuideLink> Links, bool Generated, bool CanExplain,
    string Language, bool AutoExplain = false, string? Suggestion = null);
public interface IAssistantFacade
{
    Task<GuideReply> AskAsync(Actor actor, WorkspaceChecks checks, string question, string? topic, string? page, string? language, bool quick, CancellationToken ct);
}

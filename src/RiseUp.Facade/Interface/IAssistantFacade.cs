using RiseUp.Entities.Abstractions;
using RiseUp.Facade.Common;
using RiseUp.Facade.Profiles;

namespace RiseUp.Facade.Assistance;

public sealed record GuideLink(string Label, string Href);
/// <summary>
/// Answer is text a person wrote and checked, unless Written is true. Then the cloud writer put it together from the guides.
/// Generated means a language model chose which guide to show. Backup means the cloud was asked but could not answer.
/// </summary>
public sealed record GuideReply(string Answer, string Topic, IReadOnlyList<GuideLink> Links, bool Generated, bool CanExplain,
    string Language, bool AutoExplain = false, string? Suggestion = null, bool Written = false, bool Backup = false);
public interface IAssistantFacade
{
    Task<GuideReply> AskAsync(Actor actor, WorkspaceChecks checks, string question, string? topic, string? page, string? language, bool quick, CancellationToken ct, bool choose = false);
    /// <summary>True when a cloud writer is set up, so questions leave this server.</summary>
    bool Writes { get; }
    /// <summary>An answer written from the guides this account may see, or the prepared guide when that is not possible.</summary>
    Task<GuideReply> WriteAsync(Actor actor, ShellDto shell, string question, string? topic, string? page, string? language, IReadOnlyList<GuideExchange> history, CancellationToken ct);
    /// <summary>Load the example questions and prompt before the first visitor asks something.</summary>
    Task PrepareAsync(CancellationToken ct);
}

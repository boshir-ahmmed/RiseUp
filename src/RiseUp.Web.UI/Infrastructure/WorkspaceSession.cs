using RiseUp.Facade.Profiles;

namespace RiseUp.Web.UI.Infrastructure;

/// <summary>One shell lookup per request, shared by Razor pages and navigation.</summary>
public sealed class WorkspaceSession(IProfileFacade profiles)
{
    private Task<ShellDto>? shell;

    public Task<ShellDto> ReadAsync(HttpContext context)
    {
        var actor = CurrentActor.From(context.User);
        return shell ??= actor.IsAuthenticated
            ? profiles.GetShellAsync(actor, context.RequestAborted)
            : Task.FromResult(new ShellDto("Guest", "", null, null, 0, false, false, 0, 0, 0, []));
    }
}

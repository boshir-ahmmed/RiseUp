using Microsoft.Extensions.Logging;
using RiseUp.Entities.Abstractions;
using RiseUp.Facade.Common;
using RiseUp.Facade.Profiles;

namespace RiseUp.Facade.Assistance;

public sealed partial class AssistantFacade
{
    public bool Writes => writer != null;

    public async Task<GuideReply> WriteAsync(Actor actor, ShellDto shell, string question, string? topic, string? page, string? language,
        IReadOnlyList<GuideExchange> history, CancellationToken ct)
    {
        // The prepared guide is always worked out first. It decides the reply language and is ready if the cloud is not.
        var prepared = await AskAsync(actor, shell.Checks, question, topic, page, language, true, ct);
        var text = Clean(question);
        if (writer == null || Greeting(text) || Thanks(text)) return prepared;

        var catalog = GuideCatalog.For(actor, shell.Checks).ToArray();
        var current = catalog.FirstOrDefault(t => t.Id == topic && t.Id != "tools")
            ?? catalog.FirstOrDefault(t => t.Id is not ("start" or "trade" or "rjsc" or "tools") && t.Links.Any(l => l.Href == page));
        var asked = new GuideQuestion(actor.IsAuthenticated ? actor.ViewerKey : null, question, prepared.Language == "bn",
            [.. GuideCatalog.Sources(actor, catalog)], [.. GuideCatalog.Facts(actor, shell, catalog)], history, current?.Id);
        var written = await writer.WriteAsync(asked, ct);
        if (written == null) return prepared with { Backup = true };
        var answer = written.Answer.Trim();
        if (!GuideCatalog.Trustworthy(answer, asked))
        {
            log.LogWarning("Cloud guide answer did not pass the checks");
            return prepared with { Backup = true };
        }
        // The model names guides. Only the catalog for this account turns them into buttons.
        var used = written.Guides.Distinct().Select(id => catalog.FirstOrDefault(t => t.Id == id && t.Id != "tools")).OfType<GuideTopic>()
            .Take(2).Select(t => t.Id == "intake" ? GuideCatalog.PitchHelp(t, shell.Checks) : t).ToArray();
        var links = written.Found ? used.SelectMany(t => t.Links).DistinctBy(l => l.Href).Take(3).ToArray() : [];
        return new(answer, written.Found && used.Length > 0 ? used[0].Id : "clarify", links, true, false, prepared.Language, Written: true);
    }
}

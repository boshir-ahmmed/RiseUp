using System.Diagnostics;
using RiseUp.Entities.Abstractions;
using RiseUp.Facade.Assistance;
using RiseUp.Facade.Discovery;

namespace RiseUp.Web.UI.Jobs;

/// <summary>
/// Loads the local models' reusable work once the site is listening. Pages stay available meanwhile and use their
/// normal fallbacks. A failure here is not fatal: the same work then happens on first use.
/// </summary>
public sealed class LocalAiPreparation(IServiceScopeFactory scopes, IHostApplicationLifetime lifetime, ILogger<LocalAiPreparation> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var started = new TaskCompletionSource();
        using var registration = lifetime.ApplicationStarted.Register(started.SetResult);
        await started.Task.WaitAsync(ct);
        var watch = Stopwatch.StartNew();
        // One after another, because the models share the same processor.
        var ready = await TryAsync<IMatchingFacade>("Matching", x => x.PrepareAsync(ct), ct);
        ready &= await TryAsync<IAssistantFacade>("Ask RiseUp", x => x.PrepareAsync(ct), ct);
        ready &= await TryAsync<IContentSafetyModel>("Safety check", async x =>
        {
            // Banglish uses one more model, so both paths are loaded.
            foreach (var text in new[] { "We opened a new office in Dhaka this week.", "Amra ei shoptahe Dhaka te notun office khulechi." })
                if ((await x.CheckAsync("post", text, ct)).Outcome == SafetyOutcome.Unavailable) throw new InvalidOperationException("No verdict.");
        }, ct);
        if (ready) logger.LogInformation("Local AI is ready: matching, Ask RiseUp and the safety check ({Seconds:0} seconds).", watch.Elapsed.TotalSeconds);
    }

    private async Task<bool> TryAsync<T>(string name, Func<T, Task> prepare, CancellationToken ct) where T : notnull
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await prepare(scope.ServiceProvider.GetRequiredService<T>());
            return true;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("{Name} could not be prepared ({Type}). It will load on first use.", name, ex.GetType().Name);
            return false;
        }
    }
}

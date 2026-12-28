using RiseUp.Facade.ConfidentialDocuments;
using RiseUp.Facade.ConnectionRequests;
using RiseUp.Facade.Promotions;
using RiseUp.Facade.Verification;
using RiseUp.Facade.Media;

namespace RiseUp.Web.UI.Jobs;

/// <summary>
/// Idempotent, re-runnable background jobs (request expiry, promotion clocks). For multi-instance production,
/// move these to a persistent scheduler (e.g. Quartz with a SQL job store) — the Facade calls stay the same.
/// </summary>
public sealed class ScheduledJobs(IServiceScopeFactory scopes, ILogger<ScheduledJobs> logger, IConfiguration configuration) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(configuration.GetValue("Jobs:IntervalSeconds", 60));
        using var timer = new PeriodicTimer(interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunAsync<IVerificationFacade>("Evidence erasure", x => x.ProcessEvidenceErasureAsync(stoppingToken), stoppingToken);
            await RunAsync<IVerificationFacade>("Verification expiry", x => x.ExpireDueAsync(stoppingToken), stoppingToken);
            await RunAsync<IConnectionRequestFacade>("Request expiry", x => x.ExpireDueAsync(stoppingToken), stoppingToken);
            await RunAsync<RiseUp.Facade.Investments.IFundingFacade>("Funding deadlines", x => x.ProcessDeadlinesAsync(stoppingToken), stoppingToken);
            await RunAsync<IPromotionFacade>("Promotion clock", x => x.RunClockAsync(stoppingToken), stoppingToken);
            await RunAsync<IDocumentFacade>("Document scanning", x => x.ProcessScanQueueAsync(stoppingToken), stoppingToken);
            await RunAsync<IMediaFacade>("Media scanning", x => x.ProcessScanQueueAsync(stoppingToken), stoppingToken);
        }
    }

    private async Task RunAsync<T>(string name, Func<T, Task> run, CancellationToken ct) where T : notnull
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await run(scope.ServiceProvider.GetRequiredService<T>());
            logger.LogDebug("{Job} completed at {CompletedAtUtc}", name, DateTime.UtcNow);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "{Job} failed and will retry next tick.", name);
        }
    }
}

using Microsoft.Extensions.Options;

namespace TradingPets.Api.ValuationScheduling;

internal sealed class ValuationScheduler(
    IOptions<ValuationScheduleOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger<ValuationScheduler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.IntervalSeconds));

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                stoppingToken.ThrowIfCancellationRequested();

                try
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var job = scope.ServiceProvider.GetService<IValuationJob>();
                    if (job is not null)
                    {
                        await job.RunAsync(stoppingToken);
                    }
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(exception, "The scheduled valuation job failed.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown cancels the timer wait and any active valuation job.
        }
    }
}

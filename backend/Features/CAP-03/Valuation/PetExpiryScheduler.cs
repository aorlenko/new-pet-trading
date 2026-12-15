namespace TradingPets.Api.Pets;

internal sealed class PetExpiryScheduler(IServiceScopeFactory scopeFactory, ILogger<PetExpiryScheduler> logger)
    : BackgroundService
{
    // Rescan for purchases even when the next known lifespan boundary is years away.
    private static readonly TimeSpan DiscoveryInterval = TimeSpan.FromMinutes(1);
    private readonly DateTimeOffset startedAt = DateTimeOffset.UtcNow;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var previousCheck = startedAt;
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = DiscoveryInterval;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var check = scope.ServiceProvider.GetRequiredService<PetExpiryCheck>();
                var (observedAt, nextExpiry) = await check.RunAsync(previousCheck, stoppingToken);
                previousCheck = observedAt;
                if (nextExpiry is { } expiry)
                {
                    var remaining = expiry - DateTimeOffset.UtcNow;
                    delay = TimeSpan.FromTicks(Math.Clamp(remaining.Ticks,
                        TimeSpan.TicksPerMillisecond, DiscoveryInterval.Ticks));
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "The pet expiry check failed.");
                delay = TimeSpan.FromSeconds(1);
            }

            await Task.Delay(delay, stoppingToken);
        }
    }
}

using TradingPets.Api.FeatureRegistration;

namespace TradingPets.Api.ValuationScheduling;

internal sealed class ValuationSchedulingFeature : IBackendFeature
{
    private const int MaxIntervalSeconds = (int)((uint.MaxValue - 1) / 1000);

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ValuationScheduleOptions>()
            .Bind(configuration.GetSection("ValuationScheduler"))
            .Validate(options => options.IntervalSeconds is > 0 and <= MaxIntervalSeconds,
                "ValuationScheduler:IntervalSeconds must be positive and within the supported timer range.")
            .ValidateOnStart();
        services.AddHostedService<ValuationScheduler>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
    }
}

internal sealed class ValuationScheduleOptions
{
    public int IntervalSeconds { get; set; } = 60;
}

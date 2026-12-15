using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.ValuationScheduling;

namespace TradingPets.Api.Pets;

internal sealed class ValuationFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IValuationJob, PetValuationJob>();
        services.AddScoped<PetExpiryCheck>();
        services.AddScoped<ValuationRefresh>();
        services.AddHostedService<PetExpiryScheduler>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
    }
}

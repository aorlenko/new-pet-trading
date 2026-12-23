using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;
using TradingPets.Api.Pets;

internal sealed class ValuationScenario : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/test/valuation/{petId}", async (string petId,
            PetLifecycleSnapshots snapshots, CancellationToken cancellationToken) =>
            await snapshots.GetAsync(petId, DateTimeOffset.UtcNow, cancellationToken))
            .RequireAuthorization(TraderAuthentication.Policy);
}

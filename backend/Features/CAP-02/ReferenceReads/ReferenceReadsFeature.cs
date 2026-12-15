using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;

namespace TradingPets.Api.NewPets;

internal sealed class ReferenceReadsFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration) =>
        services.AddScoped<BreedReferenceReader>();

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api/v1")
            .RequireAuthorization(TraderAuthentication.Policy);

        api.MapGet("/pet-dictionary", async (BreedReferenceReader reader, CancellationToken cancellationToken) =>
            TypedResults.Ok(new { breeds = await reader.ReadDictionaryAsync(cancellationToken) }));

        api.MapGet("/new-supply", async (BreedReferenceReader reader, CancellationToken cancellationToken) =>
            TypedResults.Ok(new { supplies = await reader.ReadSupplyAsync(cancellationToken) }));
    }
}

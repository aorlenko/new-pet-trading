namespace TradingPets.Api.FeatureRegistration;

/// <summary>
/// Defines a registration discovered in the API assembly. Implementations need a
/// public parameterless constructor and can live alongside their capability code.
/// </summary>
public interface IBackendFeature
{
    void RegisterServices(IServiceCollection services, IConfiguration configuration);

    void MapEndpoints(IEndpointRouteBuilder endpoints);
}

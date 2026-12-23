using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;

namespace TradingPets.Api.Refresh;

internal sealed class TemporaryRefreshPublisher : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration) { }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/api/v1/test/refresh", (IRefreshPublisher publisher) =>
        {
            publisher.PublishCommitted(
                RefreshSignal.ForTraders(RefreshResource.TraderPanel, "trader-a"),
                RefreshSignal.ForAllTraders(RefreshResource.Leaderboard),
                RefreshSignal.ForTraders(RefreshResource.PetLifecycle, "trader-a"),
                RefreshSignal.ForTraders(RefreshResource.TraderPanel, "trader-a"));
            return Results.NoContent();
        }).RequireAuthorization(TraderAuthentication.Policy);
}

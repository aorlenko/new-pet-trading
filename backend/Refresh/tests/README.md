# Verify refresh delivery

For a disposable verification run, save the following as
`backend/Refresh/TemporaryRefreshPublisher.cs` and start the application with
`docker compose up --build`.

```csharp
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
```

From the repository root, run
`python backend/Refresh/tests/test_refresh.py http://localhost:5173`.
It checks authentication, isolation across two independent cookie jars,
selector deduplication and the exact envelope. Remove the temporary publisher
and stop the disposable application when finished.

Run the frontend dispatch and session-switch checks with
`node --experimental-strip-types --test frontend/src/refresh/tests/subscription.test.mjs`.

using Microsoft.EntityFrameworkCore;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;
using TradingPets.Api.Listings;
using TradingPets.Api.Persistence;

namespace TradingPets.Api.Pets;

internal sealed class LifecycleReadsFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/v1/pets/{petId}/lifecycle", GetAsync)
            .RequireAuthorization(TraderAuthentication.Policy);

    private static async Task<IResult> GetAsync(string petId, HttpContext context,
        TradingPetsDbContext database, PetLifecycleSnapshots snapshots, ListingOperations listings,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrWhiteSpace(petId))
        {
            return TypedResults.BadRequest(new { code = "invalidPetId" });
        }

        var trader = context.User.GetCurrentTrader()!;
        // The snapshot and listing lookup must see the same state during a sale or listing closure.
        await using var transaction = await database.BeginTransactionAsync(cancellationToken);
        var snapshot = await snapshots.GetAsync(petId, DateTimeOffset.UtcNow, cancellationToken);
        if (snapshot is null || (snapshot.OwnerId != trader.TraderId &&
            !await listings.ActiveListings().AnyAsync(listing => listing.PetId == petId, cancellationToken)))
        {
            return TypedResults.NotFound(new { code = "petNotFound" });
        }

        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(new
        {
            snapshot.PetId,
            snapshot.BreedId,
            snapshot.AgeYears,
            snapshot.LifespanYears,
            snapshot.Health,
            snapshot.Desirability,
            snapshot.IntrinsicValue,
            snapshot.Expired,
        });
    }
}

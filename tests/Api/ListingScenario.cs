using Microsoft.EntityFrameworkCore;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Persistence;
using TradingPets.Api.Pets;
using TradingPets.Api.Refresh;

namespace TradingPets.Api.Listings.Tests;

internal sealed class ListingScenario : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration) { }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/test/listing-state/{petId}", async (
            string petId, ListingOperations listings, PetLifecycleSnapshots lifecycle) => new
        {
            activeListings = await listings.ActiveListings().Where(listing => listing.PetId == petId).ToArrayAsync(),
            pet = await lifecycle.GetAsync(petId, new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero))
        });
        endpoints.MapGet("/test/listing/{listingId}", async (string listingId, ListingOperations listings) =>
            await listings.FindAsync(listingId));
        endpoints.MapGet("/test/listings/{sellerId}", (string sellerId, ListingOperations listings) =>
            listings.ActiveListings().Where(listing => listing.SellerId == sellerId)
                .OrderByDescending(listing => listing.ListedAt).Select(listing => listing.PetId).ToArrayAsync());
        endpoints.MapPost("/test/listing/{listingId}/{commit:bool}", async (
            string listingId, bool commit, ListingOperations listings, TradingPetsDbContext database) =>
        {
            await using var transaction = await database.BeginTransactionAsync();
            var closed = await listings.TryCloseAsync(listingId);
            if (commit)
            {
                await transaction.CommitAsync();
            }
            return closed;
        });
        endpoints.MapPost("/test/listing-refresh-barrier", (IRefreshPublisher publisher) =>
        {
            publisher.PublishCommitted(RefreshSignal.ForAllTraders(RefreshResource.Leaderboard));
            return Results.NoContent();
        });
    }
}

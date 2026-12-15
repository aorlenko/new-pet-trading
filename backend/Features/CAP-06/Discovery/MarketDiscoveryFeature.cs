using Microsoft.EntityFrameworkCore;
using TradingPets.Api.Bids;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;
using TradingPets.Api.Listings;
using TradingPets.Api.Persistence;
using TradingPets.Api.Pets;
using TradingPets.Api.ReferenceData;

namespace TradingPets.Api.MarketDiscovery;

internal sealed class MarketDiscoveryFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/market/listings", GetMarketAsync)
            .RequireAuthorization(TraderAuthentication.Policy);
        endpoints.MapGet("/api/v1/listings/{listingId}/analysis", GetAnalysisAsync)
            .RequireAuthorization(TraderAuthentication.Policy);
    }

    private static async Task<IResult> GetMarketAsync(HttpContext context, TradingPetsDbContext database,
        ListingOperations listings, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var rows = await (
            from listing in listings.ActiveListings()
            join pet in database.Set<Pet>() on listing.PetId equals pet.Id
            join breed in database.Set<Breed>() on pet.BreedId equals breed.Id
            join supply in database.Set<BreedSupply>() on breed.Id equals supply.BreedId
            join trade in database.Set<PetTradePrice>() on pet.Id equals trade.PetId into trades
            from latestTrade in trades.DefaultIfEmpty()
            orderby listing.ListedAt descending, listing.ListingId
            select new
            {
                Listing = new { listing.ListingId, listing.PetId, listing.SellerId, listing.AskingPrice, listing.ListedAt },
                BreedId = breed.Id,
                BreedName = breed.Name,
                MostRecentTradePrice = (decimal?)latestTrade.Price,
                NewSupplyCount = supply.Remaining,
            }).ToArrayAsync(cancellationToken);

        return TypedResults.Ok(new { Listings = rows });
    }

    private static async Task<IResult> GetAnalysisAsync(string listingId, HttpContext context,
        TradingPetsDbContext database, ListingOperations listings, PetLifecycleSnapshots snapshots,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrWhiteSpace(listingId))
        {
            return TypedResults.BadRequest(new { code = "invalidListingId" });
        }

        // Keep listing visibility and the pet snapshot consistent across concurrent sales and withdrawals.
        await using var transaction = await database.BeginTransactionAsync(cancellationToken);
        var petId = await listings.ActiveListings().Where(listing => listing.ListingId == listingId)
            .Select(listing => listing.PetId).SingleOrDefaultAsync(cancellationToken);
        if (petId is null)
        {
            return TypedResults.NotFound(new { code = "listingNotFound" });
        }

        var snapshot = await snapshots.GetAsync(petId, DateTimeOffset.UtcNow, cancellationToken)
            ?? throw new InvalidOperationException("The listing must reference a pet.");
        var breed = await database.Set<Breed>().FindAsync([snapshot.BreedId], cancellationToken)
            ?? throw new InvalidOperationException("The pet must reference a breed.");

        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(new
        {
            BreedName = breed.Name,
            Pet = new
            {
                snapshot.PetId, snapshot.BreedId, snapshot.AgeYears, snapshot.LifespanYears,
                snapshot.Health, snapshot.Desirability, snapshot.IntrinsicValue, snapshot.Expired,
            },
            breed.MaintenanceCost,
        });
    }
}

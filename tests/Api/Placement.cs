using TradingPets.Api.Bids;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;
using TradingPets.Api.Listings;
using TradingPets.Api.Persistence;
using TradingPets.Api.Refresh;

namespace TradingPets.Testing;

internal sealed class BidPlacementScenario : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration) { }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/test/batch", ApplyBatchAsync);
        endpoints.MapPost("/test/release/{listingId}/{outcome}", ReleaseAsync);
    }

    private static async Task<IResult> ApplyBatchAsync(BidRequest[] requests, BidPlacementOperations bids,
        TradingPetsDbContext database, IRefreshPublisher publisher)
    {
        await using var transaction = await database.BeginTransactionAsync();
        var (batch, error) = await bids.ValidateBatchAsync(ExerciseTraders.All[2], requests);
        if (error is not null)
        {
            return Results.Json(error, statusCode: error.Status);
        }

        var changes = await bids.ApplyBatchAsync(batch!);
        await database.SaveChangesAsync();
        await transaction.CommitAsync();
        publisher.PublishCommitted(changes.SelectMany(change => change.RefreshSignals).ToArray());
        return Results.Ok(changes.Select(change => change.Bid.BidId));
    }

    private static async Task<IResult> ReleaseAsync(string listingId, BidStatus outcome, bool commit,
        string? expectedBidId, bool close, BidPlacementOperations bids, ListingOperations listings,
        TradingPetsDbContext database)
    {
        await using var transaction = await database.BeginTransactionAsync();
        if (close)
        {
            await listings.TryCloseAsync(listingId);
        }

        var bid = await bids.ReleaseActiveAsync(listingId, outcome, close ? "listing withdrawn" : null, expectedBidId);
        if (commit && bid is not null)
        {
            await database.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        return bid is null ? Results.NotFound() : Results.Ok(bid);
    }

}

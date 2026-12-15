using Microsoft.EntityFrameworkCore;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;
using TradingPets.Api.Listings;
using TradingPets.Api.Notifications;
using TradingPets.Api.Persistence;
using TradingPets.Api.Pets;
using TradingPets.Api.ReferenceData;
using TradingPets.Api.Refresh;

namespace TradingPets.Api.Bids;

internal sealed class BidSettlementFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration) =>
        services.AddCapabilityMigrations<TradePriceMigrationContext>("TradePrices", typeof(PetMigrationContext));

    public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/api/v1/bids/{bidId}/accept", AcceptAsync)
            .RequireAuthorization(TraderAuthentication.Policy);

    private static async Task<IResult> AcceptAsync(string bidId, HttpContext context,
        TradingPetsDbContext database, ListingOperations listings, PetOperations pets,
        BidPlacementOperations bids, BidNoticeWriter notices, IRefreshPublisher refresh,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var seller = context.User.GetCurrentTrader()!;

        // SQLite serializes writers from the beginning of the transaction, before checking the bid.
        await using var transaction = await database.BeginTransactionAsync(cancellationToken);
        var bid = await database.Set<Bid>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.BidId == bidId, cancellationToken);
        var listing = bid is null ? null : await listings.FindAsync(bid.ListingId, cancellationToken);
        if (bid is null || listing is null || listing.SellerId != seller.TraderId)
        {
            return TypedResults.NotFound(new { code = "bid_not_found", message = "The bid was not found." });
        }

        if (bid.Status != BidStatus.Active || !listing.IsActive || listing.PetId != bid.PetId ||
            bid.BuyerId == seller.TraderId)
        {
            return Inactive();
        }

        if (!await pets.TryTransferAsync(bid.PetId, seller.TraderId, bid.BuyerId, cancellationToken) ||
            !await listings.TryCloseAsync(listing.ListingId, cancellationToken) ||
            await bids.ReleaseActiveAsync(listing.ListingId, BidStatus.Settled,
                expectedBidId: bid.BidId, cancellationToken: cancellationToken) is null)
        {
            return Inactive();
        }

        var breed = await (
            from pet in database.Set<Pet>()
            join reference in database.Set<Breed>() on pet.BreedId equals reference.Id
            where pet.Id == bid.PetId
            select reference.Name).SingleAsync(cancellationToken);

        var lastPrice = await database.Set<PetTradePrice>().FindAsync([bid.PetId], cancellationToken);
        if (lastPrice is null)
        {
            database.Add(new PetTradePrice { PetId = bid.PetId, Price = bid.Amount });
        }
        else
        {
            lastPrice.Price = bid.Amount;
        }

        var buyer = BidPlacementOperations.Trader(bid.BuyerId);
        var parties = notices.Append(new(BidNoticeOutcome.Accepted, bid.PetId,
            breed, bid.Amount, seller, buyer, DateTimeOffset.UtcNow));
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // Before closure, any authenticated trader could read lifecycle and analysis via this listing.
        refresh.PublishCommitted(
            RefreshSignal.ForAllTraders(RefreshResource.MarketView),
            RefreshSignal.ForAllTraders(RefreshResource.PetAnalysis),
            RefreshSignal.ForAllTraders(RefreshResource.PetLifecycle),
            RefreshSignal.ForAllTraders(RefreshResource.Leaderboard),
            RefreshSignal.ForTraders(RefreshResource.OwnBids, buyer.TraderId),
            RefreshSignal.ForTraders(RefreshResource.SellerActiveBid, seller.TraderId),
            RefreshSignal.ForTraders(RefreshResource.TraderPanel, parties),
            RefreshSignal.ForTraders(RefreshResource.Notifications, parties));

        return TypedResults.Ok(new
        {
            bid.BidId, bid.ListingId, bid.PetId,
            SellerTraderId = seller.TraderId, BuyerTraderId = buyer.TraderId,
            Price = bid.Amount, MostRecentSecondaryMarketTradePrice = bid.Amount,
        });
    }

    private static IResult Inactive() =>
        TypedResults.Conflict(new { code = "bid_inactive", message = "The bid is no longer active." });
}

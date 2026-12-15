using Microsoft.EntityFrameworkCore;
using TradingPets.Api.Bids;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;
using TradingPets.Api.Listings;
using TradingPets.Api.Notifications;
using TradingPets.Api.Persistence;
using TradingPets.Api.Pets;
using TradingPets.Api.ReferenceData;
using TradingPets.Api.Refresh;

namespace TradingPets.Api.Listings;

internal sealed class ListingWithdrawalFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/api/v1/listings/{listingId}/withdraw", WithdrawAsync)
            .RequireAuthorization(TraderAuthentication.Policy);

    private static async Task<IResult> WithdrawAsync(string listingId, HttpContext context,
        TradingPetsDbContext database, ListingOperations listings, BidPlacementOperations bids,
        BidNoticeWriter notices, PetLifecycleSnapshots snapshots, IRefreshPublisher refresh,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(listingId))
        {
            return Error(400, "invalid_listing_id", "A listing ID is required.");
        }

        var seller = context.User.GetCurrentTrader()!;
        // SQLite serializes competing listing and bid writers from the start of this transaction.
        await using var transaction = await database.BeginTransactionAsync(cancellationToken);
        var listing = await listings.FindAsync(listingId, cancellationToken);
        if (listing is null)
        {
            return Error(404, "listing_not_found", "The listing does not exist.");
        }

        if (listing.SellerId != seller.TraderId)
        {
            return Error(403, "listing_not_yours", "You can withdraw only your own listings.");
        }

        if (!listing.IsActive || !await listings.TryCloseAsync(listingId, cancellationToken))
        {
            return Error(409, "listing_not_active", "This listing is no longer active.");
        }

        var signals = new List<RefreshSignal>
        {
            RefreshSignal.ForAllTraders(RefreshResource.MarketView),
            RefreshSignal.ForAllTraders(RefreshResource.PetAnalysis),
            // Before closure the listing authorized all Traders. The seller retains lifecycle access.
            RefreshSignal.ForTraders(RefreshResource.PetLifecycle, ExerciseTraders.All
                .Where(trader => trader.TraderId != seller.TraderId).Select(trader => trader.TraderId).ToArray()),
            RefreshSignal.ForTraders(RefreshResource.TraderPanel, seller.TraderId),
            RefreshSignal.ForTraders(RefreshResource.SellerActiveBid, seller.TraderId),
        };
        var bid = await bids.ReleaseActiveAsync(listingId, BidStatus.Rejected, "listing withdrawn",
            cancellationToken: cancellationToken);
        if (bid is not null)
        {
            var now = DateTimeOffset.UtcNow;
            var pet = await snapshots.GetAsync(listing.PetId, now, cancellationToken)
                ?? throw new InvalidOperationException("The listing must reference a pet.");
            var breed = await database.Set<Breed>().FindAsync([pet.BreedId], cancellationToken)
                ?? throw new InvalidOperationException("The pet must reference a breed.");
            var recipients = notices.Append(new(BidNoticeOutcome.ListingWithdrawn, pet.PetId, breed.Name,
                bid.Amount, seller, BidPlacementOperations.Trader(bid.BuyerId), now));
            signals.Add(RefreshSignal.ForTraders(RefreshResource.OwnBids, bid.BuyerId));
            signals.Add(RefreshSignal.ForTraders(RefreshResource.TraderPanel, bid.BuyerId));
            signals.Add(RefreshSignal.ForTraders(RefreshResource.Notifications, recipients));

            var lastTradePrice = await LatestTradePriceAsync(database, pet.PetId, cancellationToken);
            // Releasing cash preserves the bidder's available-plus-locked total.
            if (bid.Amount != (lastTradePrice ?? pet.IntrinsicValue))
            {
                signals.Add(RefreshSignal.ForAllTraders(RefreshResource.Leaderboard));
            }

            await database.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        refresh.PublishCommitted(signals.ToArray());
        return TypedResults.Ok(new { listing.ListingId, listing.PetId, status = "withdrawn" });
    }

    private static Task<decimal?> LatestTradePriceAsync(TradingPetsDbContext database, string petId,
        CancellationToken cancellationToken) =>
        // A pet has one active listing at a time, and settlement closes it before it can be relisted.
        (from settled in database.Set<Bid>()
         join listing in database.Set<Listing>() on settled.ListingId equals listing.ListingId
         where settled.PetId == petId && settled.Status == BidStatus.Settled
         orderby listing.ListedAt descending
         select (decimal?)settled.Amount).FirstOrDefaultAsync(cancellationToken);

    private static IResult Error(int status, string code, string message) =>
        TypedResults.Json(new { code, message }, statusCode: status);
}

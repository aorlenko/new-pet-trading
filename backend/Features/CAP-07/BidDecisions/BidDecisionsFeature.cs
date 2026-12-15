using Microsoft.AspNetCore.Authentication;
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

internal sealed class BidDecisionsFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration) =>
        services.AddScoped<BidDecisions>();

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/v1/bids/{bidId}/withdraw",
            (string bidId, HttpContext context, BidDecisions decisions, CancellationToken cancellationToken) =>
                decisions.ApplyAsync(bidId, context, BidStatus.Withdrawn, cancellationToken));
        endpoints.MapPost("/api/v1/bids/{bidId}/reject",
            (string bidId, HttpContext context, BidDecisions decisions, CancellationToken cancellationToken) =>
                decisions.ApplyAsync(bidId, context, BidStatus.Rejected, cancellationToken));
    }
}

internal sealed class BidDecisions(TradingPetsDbContext database, BidPlacementOperations bids,
    ListingOperations listings, BidNoticeWriter notices, IRefreshPublisher refresh)
{
    internal async Task<IResult> ApplyAsync(string bidId, HttpContext context, BidStatus outcome,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        // The bid contract requires a JSON challenge, so authenticate the Trader scheme here.
        var session = await context.AuthenticateAsync(TraderAuthentication.Scheme);
        if (session.Principal?.GetCurrentTrader() is not { } trader)
        {
            return Error(401, "trader_credentials_required", "A valid Trader session is required.");
        }

        var withdrawing = outcome == BidStatus.Withdrawn;
        // SQLite serializes writers before either decision can inspect the active bid.
        await using var transaction = await database.BeginTransactionAsync(cancellationToken);
        var bid = await database.Set<Bid>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.BidId == bidId, cancellationToken);
        var listing = bid is null ? null : await listings.FindAsync(bid.ListingId, cancellationToken);
        if (bid is null || listing is null || trader.TraderId != (withdrawing ? bid.BuyerId : listing.SellerId))
        {
            return Error(404, "bid_not_found", "The bid was not found.");
        }

        var pet = await (
            from row in database.Set<Pet>()
            join breed in database.Set<Breed>() on row.BreedId equals breed.Id
            where row.Id == bid.PetId
            select new { row.OwnerId, Breed = breed.Name }).SingleOrDefaultAsync(cancellationToken);
        if (!withdrawing && pet?.OwnerId != trader.TraderId)
        {
            return Error(404, "bid_not_found", "The bid was not found.");
        }

        if (!listing.IsActive || bid.Status != BidStatus.Active || listing.PetId != bid.PetId ||
            pet?.OwnerId != listing.SellerId)
        {
            return Error(409, "bid_inactive", "The bid is no longer active.");
        }

        var released = await bids.ReleaseActiveAsync(listing.ListingId, outcome,
            expectedBidId: bid.BidId, cancellationToken: cancellationToken);
        if (released is null)
        {
            return Error(409, "bid_inactive", "The bid is no longer active.");
        }

        var recipients = notices.Append(new(withdrawing ? BidNoticeOutcome.BidWithdrawn : BidNoticeOutcome.Rejected,
            released.PetId, pet.Breed, released.Amount, BidPlacementOperations.Trader(listing.SellerId),
            BidPlacementOperations.Trader(released.BuyerId), DateTimeOffset.UtcNow));

        var signals = new List<RefreshSignal>
        {
            RefreshSignal.ForTraders(RefreshResource.OwnBids, released.BuyerId),
            RefreshSignal.ForTraders(RefreshResource.TraderPanel, released.BuyerId, listing.SellerId),
            RefreshSignal.ForTraders(RefreshResource.SellerActiveBid, listing.SellerId),
            RefreshSignal.ForTraders(RefreshResource.Notifications, recipients),
            // Removing the active valuation input can change the listed pet's market value and owner total.
            RefreshSignal.ForAllTraders(RefreshResource.MarketView),
            RefreshSignal.ForAllTraders(RefreshResource.PetAnalysis),
            RefreshSignal.ForAllTraders(RefreshResource.Leaderboard),
        };

        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        refresh.PublishCommitted(signals.ToArray());

        return withdrawing
            ? TypedResults.Ok(new { released.BidId, released.ListingId, released.PetId, released.Amount, Status = "withdrawn" })
            : TypedResults.NoContent();
    }

    private static IResult Error(int status, string code, string message) =>
        TypedResults.Json(new { code, message }, statusCode: status);
}

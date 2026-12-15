using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;
using TradingPets.Api.Listings;
using TradingPets.Api.Persistence;
using TradingPets.Api.Refresh;

namespace TradingPets.Api.Bids;

internal sealed class BidPlacementFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddCapabilityMigrations<BidMigrationContext>("Bids", typeof(ListingMigrationContext));
        services.AddScoped<BidPlacementOperations>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/v1/listings/{listingId}/bids", PlaceAsync)
            .RequireAuthorization(TraderAuthentication.Policy);
        endpoints.MapGet("/api/v1/me/bids", ListOwnAsync)
            .RequireAuthorization(TraderAuthentication.Policy);
        endpoints.MapGet("/api/v1/listings/{listingId}/active-bid", GetForSellerAsync)
            .RequireAuthorization(TraderAuthentication.Policy);
    }

    private static async Task<IResult> PlaceAsync(string listingId, HttpContext context,
        TradingPetsDbContext database, BidPlacementOperations bids, IRefreshPublisher refresh,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        PlaceBidBody? body;
        try
        {
            body = context.Request.HasJsonContentType()
                ? await context.Request.ReadFromJsonAsync<PlaceBidBody>(cancellationToken)
                : null;
        }
        catch (JsonException)
        {
            return Error(BidPlacementOperations.InvalidRequest);
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status400BadRequest)
        {
            return Error(BidPlacementOperations.InvalidRequest);
        }

        if (body?.Amount is not { } amount || amount < 0)
        {
            return Error(BidPlacementOperations.InvalidRequest);
        }

        var buyer = context.User.GetCurrentTrader()!;
        // SQLite serializes writers from the beginning of this transaction.
        await using var transaction = await database.BeginTransactionAsync(cancellationToken);
        var (change, error) = await bids.PlaceAsync(buyer, new(listingId, amount), cancellationToken);
        if (change is null)
        {
            return Error(error!);
        }

        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        refresh.PublishCommitted(change.RefreshSignals.ToArray());

        var bid = ToResponse(change.Bid);
        return error is null
            ? TypedResults.Json(bid, statusCode: StatusCodes.Status201Created)
            : TypedResults.Json(new { error.Code, error.Message, bid }, statusCode: error.Status);
    }

    private static async Task<IResult> ListOwnAsync(
        HttpContext context, TradingPetsDbContext database, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var buyerId = context.User.GetCurrentTrader()!.TraderId;
        var bids = await database.Set<Bid>().AsNoTracking()
            .Where(bid => bid.BuyerId == buyerId && bid.Status != BidStatus.Settled)
            .ToArrayAsync(cancellationToken);
        return TypedResults.Ok(new { bids = bids.Select(ToResponse).ToArray() });
    }

    private static async Task<IResult> GetForSellerAsync(string listingId, HttpContext context,
        TradingPetsDbContext database, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var sellerId = context.User.GetCurrentTrader()!.TraderId;
        var result = await (
            from listing in database.Set<Listing>().AsNoTracking()
            where listing.ListingId == listingId && listing.SellerId == sellerId
            join active in database.Set<Bid>().AsNoTracking().Where(bid => bid.Status == BidStatus.Active)
                on listing.ListingId equals active.ListingId into activeBids
            from bid in activeBids.DefaultIfEmpty()
            select new { listing.IsActive, Bid = bid }).SingleOrDefaultAsync(cancellationToken);

        if (result is null)
        {
            return Error(BidPlacementOperations.ListingNotFound);
        }

        if (!result.IsActive)
        {
            return Error(BidPlacementOperations.ListingInactive);
        }

        if (result.Bid is not { } activeBid)
        {
            return TypedResults.NoContent();
        }

        return TypedResults.Ok(new
        {
            activeBid.BidId, activeBid.ListingId, activeBid.PetId, activeBid.Amount,
            Status = "active",
            BuyerTraderId = activeBid.BuyerId,
            BuyerTraderName = BidPlacementOperations.Trader(activeBid.BuyerId).DisplayName,
        });
    }

    private static BidResponse ToResponse(Bid bid) => new(bid.BidId, bid.ListingId, bid.PetId,
        bid.Amount, bid.Status.ToString().ToLowerInvariant(), bid.Reason);

    private static IResult Error(BidPlacementError error) =>
        TypedResults.Json(new { error.Code, error.Message }, statusCode: error.Status);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record PlaceBidBody([property: JsonNumberHandling(JsonNumberHandling.Strict)] decimal? Amount);

    private sealed record BidResponse(string BidId, string ListingId, string PetId, decimal Amount, string Status,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason);
}

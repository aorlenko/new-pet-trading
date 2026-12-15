using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;
using TradingPets.Api.Persistence;
using TradingPets.Api.Pets;
using TradingPets.Api.Refresh;

namespace TradingPets.Api.Listings;

internal sealed class ListingsFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddCapabilityMigrations<ListingMigrationContext>("Listings", typeof(PetMigrationContext));
        services.AddScoped<ListingOperations>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/api/v1/listings", CreateAsync).RequireAuthorization(TraderAuthentication.Policy);

    private static async Task<IResult> CreateAsync(HttpContext context, TradingPetsDbContext database,
        ListingOperations listings, IRefreshPublisher refresh, CancellationToken cancellationToken)
    {
        if (!context.Request.HasJsonContentType())
        {
            return InvalidRequest();
        }

        CreateListingRequest? request;
        try
        {
            request = await context.Request.ReadFromJsonAsync<CreateListingRequest>(cancellationToken);
        }
        catch (JsonException)
        {
            return InvalidRequest();
        }
        catch (BadHttpRequestException error) when (error.StatusCode == StatusCodes.Status400BadRequest)
        {
            return InvalidRequest();
        }

        if (request is null || string.IsNullOrWhiteSpace(request.PetId) || request.AskingPrice <= 0)
        {
            return InvalidRequest();
        }

        var sellerId = context.User.GetCurrentTrader()!.TraderId;
        // SQLite's write transaction serializes ownership and active-listing checks with competing writes.
        await using var transaction = await database.BeginTransactionAsync(cancellationToken);
        var ownerId = await database.Set<Pet>().Where(pet => pet.Id == request.PetId)
            .Select(pet => pet.OwnerId).SingleOrDefaultAsync(cancellationToken);
        if (ownerId is null)
        {
            return Error(404, "pet_not_found", "The pet does not exist.");
        }
        if (ownerId != sellerId)
        {
            return Error(403, "pet_not_owned", "You can list only pets you own.");
        }
        if (await listings.ActiveListings().AnyAsync(listing => listing.PetId == request.PetId, cancellationToken))
        {
            return Error(409, "listing_already_active", "Withdraw the active listing before relisting this pet.");
        }

        var listing = new Listing
        {
            ListingId = Guid.NewGuid().ToString("N"),
            PetId = request.PetId,
            SellerId = sellerId,
            AskingPrice = request.AskingPrice,
            ListedAt = DateTimeOffset.UtcNow
        };
        database.Add(listing);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        refresh.PublishCommitted(
            RefreshSignal.ForAllTraders(RefreshResource.MarketView),
            RefreshSignal.ForAllTraders(RefreshResource.PetAnalysis),
            RefreshSignal.ForTraders(RefreshResource.TraderPanel, listing.SellerId));

        return TypedResults.Json(new
        {
            listing.ListingId, listing.PetId, listing.SellerId, listing.AskingPrice, listing.ListedAt
        }, statusCode: StatusCodes.Status201Created);
    }

    private static IResult InvalidRequest() =>
        Error(400, "invalid_listing_request", "Provide a pet ID and an asking price greater than zero.");

    private static IResult Error(int status, string code, string message) =>
        TypedResults.Json(new { code, message }, statusCode: status);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record CreateListingRequest(string? PetId,
        [property: JsonNumberHandling(JsonNumberHandling.Strict)] decimal AskingPrice);
}

using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using TradingPets.Api.Bids;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;
using TradingPets.Api.Persistence;
using TradingPets.Api.Refresh;

namespace TradingPets.Api.BatchBidding;

internal sealed class BatchBiddingFeature : IBackendFeature
{
    private static readonly JsonSerializerOptions RequestJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
    };

    public void RegisterServices(IServiceCollection services, IConfiguration configuration) { }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/api/v1/bids/batch", SubmitAsync);

    private static async Task<IResult> SubmitAsync(HttpContext context, TradingPetsDbContext database,
        BidPlacementOperations bids, IRefreshPublisher refresh, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var session = await context.AuthenticateAsync(TraderAuthentication.Scheme);
        if (session.Principal?.GetCurrentTrader() is not { } buyer)
        {
            return Error(new(401, "trader_credentials_required", "A valid Trader session is required."));
        }

        var (requests, requestError) = await ReadRequestsAsync(context.Request, cancellationToken);
        if (requestError is not null)
        {
            return Error(requestError);
        }

        await using var transaction = await database.BeginTransactionAsync(cancellationToken);
        var (batch, error) = await bids.ValidateBatchAsync(buyer, requests!, cancellationToken);
        if (error is not null)
        {
            return Error(error);
        }

        var changes = await bids.ApplyBatchAsync(batch!, cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        refresh.PublishCommitted(changes.SelectMany(change => change.RefreshSignals).ToArray());

        return TypedResults.Json(new
        {
            Bids = changes.Select(change => new
            {
                change.Bid.BidId,
                change.Bid.ListingId,
                change.Bid.PetId,
                change.Bid.Amount,
                Status = "active",
            }).ToArray(),
        }, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<(BidRequest[]? Requests, BidPlacementError? Error)> ReadRequestsAsync(
        HttpRequest request, CancellationToken cancellationToken)
    {
        var invalidRequest = BidPlacementOperations.InvalidRequest;
        BatchBody? body;
        try
        {
            body = request.HasJsonContentType()
                ? await request.ReadFromJsonAsync<BatchBody>(RequestJson, cancellationToken)
                : null;
        }
        catch (JsonException)
        {
            return (null, invalidRequest);
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status400BadRequest)
        {
            return (null, invalidRequest);
        }

        if (body?.Bids is not { } entries)
        {
            return (null, invalidRequest);
        }

        var requests = new BidRequest[entries.Length];
        for (var index = 0; index < entries.Length; index++)
        {
            BatchEntry? entry;
            try
            {
                entry = entries[index].Deserialize<BatchEntry>(RequestJson);
            }
            catch (JsonException)
            {
                return (null, invalidRequest with { BidIndex = index });
            }

            if (string.IsNullOrWhiteSpace(entry?.ListingId) || entry.Amount is not >= 0)
            {
                return (null, invalidRequest with { BidIndex = index });
            }

            requests[index] = new(entry.ListingId, entry.Amount.Value);
        }

        return (requests, null);
    }

    private static IResult Error(BidPlacementError error) =>
        TypedResults.Json(new BatchError(error.Code, error.Message, error.BidIndex), statusCode: error.Status);

    private sealed record BatchBody(JsonElement[]? Bids);
    private sealed record BatchEntry(string? ListingId, decimal? Amount);
    private sealed record BatchError(string Code, string Message,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? BidIndex);
}

using System.Text.Json;
using System.Text.Json.Serialization;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;

namespace TradingPets.Api.NewPets;

internal sealed class NewPetPurchaseFeature : IBackendFeature
{
    private static readonly JsonSerializerOptions RequestJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
    };

    public void RegisterServices(IServiceCollection services, IConfiguration configuration) =>
        services.AddScoped<NewPetPurchases>();

    public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/api/v1/new-pet-purchases", PurchaseAsync)
            .RequireAuthorization(TraderAuthentication.Policy);

    private static async Task<IResult> PurchaseAsync(
        HttpContext context, NewPetPurchases purchases, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!context.Request.HasJsonContentType())
        {
            return InvalidRequest();
        }

        PurchaseRequest? request;
        try
        {
            request = await JsonSerializer.DeserializeAsync<PurchaseRequest>(
                context.Request.Body, RequestJson, cancellationToken);
        }
        catch (JsonException)
        {
            return InvalidRequest();
        }

        if (request?.Lines is not { Length: > 0 } lines)
        {
            return InvalidRequest();
        }

        var quantities = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            if (line is null || string.IsNullOrEmpty(line.Breed) || line.Quantity <= 0)
            {
                return InvalidRequest();
            }

            quantities[line.Breed] = quantities.GetValueOrDefault(line.Breed) + line.Quantity;
        }

        return await purchases.ExecuteAsync(context.User.GetCurrentTrader()!.TraderId, quantities, cancellationToken);
    }

    internal static IResult InvalidRequest() => TypedResults.BadRequest(new { code = "invalid_request" });

    private sealed record PurchaseRequest(PurchaseLine?[]? Lines);
    private sealed record PurchaseLine(string? Breed, long Quantity);
}

using Microsoft.AspNetCore.Authentication;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;

namespace TradingPets.Api.Portfolio;

internal sealed class PortfolioFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration) =>
        services.AddScoped<PortfolioReader>();

    public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/v1/me/trader-panel", GetAsync);

    private static async Task<IResult> GetAsync(HttpContext context, PortfolioReader portfolio,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        // Authenticate the Trader session explicitly to return the panel contract's JSON challenge.
        var session = await context.AuthenticateAsync(TraderAuthentication.Scheme);
        var trader = session.Principal?.GetCurrentTrader();
        if (!session.Succeeded || trader is null)
        {
            return TypedResults.Json(new { code = "authenticationRequired" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        return TypedResults.Ok(await portfolio.ReadPanelAsync(trader.TraderId, cancellationToken));
    }
}

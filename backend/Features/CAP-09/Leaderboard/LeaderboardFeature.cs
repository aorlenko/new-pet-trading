using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;
using TradingPets.Api.Persistence;
using TradingPets.Api.Portfolio;

namespace TradingPets.Api.Leaderboard;

internal sealed class LeaderboardFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration) { }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/v1/leaderboard", ReadAsync)
            .RequireAuthorization(TraderAuthentication.Policy);

    private static async Task<IResult> ReadAsync(
        HttpContext context, TradingPetsDbContext database, PortfolioReader portfolio,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        // All totals must reflect the same committed market state.
        await using var transaction = await database.BeginTransactionAsync(cancellationToken);
        var entries = new List<LeaderboardEntry>(ExerciseTraders.All.Count);
        foreach (var trader in ExerciseTraders.All)
        {
            var total = await portfolio.GetTotalAsync(trader.TraderId, cancellationToken);
            entries.Add(new LeaderboardEntry(trader.DisplayName, total));
        }

        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Ok(new { entries });
    }

    private sealed record LeaderboardEntry(string TraderName, decimal TotalPortfolioValue);
}

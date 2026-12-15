using Microsoft.EntityFrameworkCore;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;
using TradingPets.Api.Persistence;

namespace TradingPets.Api.Notifications;

internal sealed class NotificationFeedFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddCapabilityMigrations<NotificationMigrationContext>("Notifications");
        services.AddScoped<BidNoticeWriter>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/v1/me/notifications", ListAsync)
            .RequireAuthorization(TraderAuthentication.Policy);

    private static async Task<IResult> ListAsync(
        HttpContext context, TradingPetsDbContext database, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var trader = context.User.GetCurrentTrader()!;
        var notifications = await database.Set<BidNotice>().AsNoTracking()
            .Where(notice => notice.RecipientId == trader.TraderId)
            .OrderBy(notice => notice.OccurredAtUtcTicks)
            .ThenBy(notice => notice.Sequence)
            .Select(notice => new Notification(
                notice.NotificationId,
                notice.Kind,
                new Pet(notice.PetId, notice.Breed),
                notice.Price,
                notice.Counterparty,
                notice.Message))
            .ToArrayAsync(cancellationToken);

        return TypedResults.Ok(new { notifications });
    }

    private sealed record Pet(string PetId, string Breed);
    private sealed record Notification(
        string NotificationId, string Kind, Pet Pet, decimal Price, string Counterparty, string Message);
}

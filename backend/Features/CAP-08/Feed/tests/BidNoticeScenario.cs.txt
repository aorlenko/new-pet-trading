using Microsoft.EntityFrameworkCore;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;
using TradingPets.Api.Persistence;
using TradingPets.Api.Refresh;

namespace TradingPets.Api.Notifications.Tests;

internal sealed class BidNoticeScenario : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration) { }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/v1/test/notices/{commit:bool}", RunAsync)
            .RequireAuthorization(TraderAuthentication.Policy);
        endpoints.MapPost("/api/v1/test/refresh-barrier", (IRefreshPublisher publisher) =>
        {
            publisher.PublishCommitted(RefreshSignal.ForAllTraders(RefreshResource.MarketView));
            return Results.NoContent();
        }).RequireAuthorization(TraderAuthentication.Policy);
    }

    private static async Task<IResult> RunAsync(
        bool commit, TradingPetsDbContext database, BidNoticeWriter writer, IRefreshPublisher publisher)
    {
        var seller = ExerciseTraders.All[0];
        var bidder = ExerciseTraders.All[1];
        var time = DateTimeOffset.Parse("2026-12-15T12:30:00Z");
        var example = new BidNoticeEvent(BidNoticeOutcome.Accepted, "poodle-1", "Poodle", 50m, seller, bidder, time);
        await using var transaction = await database.BeginTransactionAsync();
        var before = await database.Set<BidNotice>().CountAsync();
        var recipients = new HashSet<string>();
        recipients.UnionWith(writer.Append(example));
        recipients.UnionWith(writer.Append(example with { Outcome = BidNoticeOutcome.BidWithdrawn, Price = 49m }));
        recipients.UnionWith(writer.Append(example with { Outcome = BidNoticeOutcome.ListingWithdrawn, Price = 40m }));
        recipients.UnionWith(writer.Append(example with { Outcome = BidNoticeOutcome.NewHighest, OccurredAt = time.AddMinutes(-2) }));
        recipients.UnionWith(writer.Append(example with
        {
            Outcome = BidNoticeOutcome.Outbid, Price = 40.25m, OutbidBy = ExerciseTraders.All[2],
        }));
        recipients.UnionWith(writer.Append(example with { Outcome = BidNoticeOutcome.Rejected, Price = 42m }));
        if (await database.Set<BidNotice>().CountAsync() != before)
        {
            throw new InvalidOperationException("The writer saved staged notices.");
        }

        await database.SaveChangesAsync();
        if (commit)
        {
            await transaction.CommitAsync();
            publisher.PublishCommitted(RefreshSignal.ForTraders(RefreshResource.Notifications, recipients.ToArray()));
        }
        else
        {
            await transaction.RollbackAsync();
        }

        return Results.Ok(recipients.Order().ToArray());
    }
}

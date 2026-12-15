using Microsoft.EntityFrameworkCore;
using TradingPets.Api.Listings;
using TradingPets.Api.Refresh;

namespace TradingPets.Api.Pets;

internal sealed class ValuationRefresh(ListingOperations listings, IRefreshPublisher publisher)
{
    internal async Task<RefreshSignal[]> SelectAsync(IReadOnlyCollection<PetLifecycleSnapshot> changed,
        bool leaderboardChanged, CancellationToken cancellationToken)
    {
        if (changed.Count == 0)
        {
            return [];
        }

        var petIds = changed.Select(pet => pet.PetId).ToArray();
        var ownerIds = changed.Select(pet => pet.OwnerId).Distinct(StringComparer.Ordinal).ToArray();
        var hasActiveListing = await listings.ActiveListings()
            .AnyAsync(listing => petIds.Contains(listing.PetId), cancellationToken);

        var signals = new List<RefreshSignal>
        {
            RefreshSignal.ForTraders(RefreshResource.TraderPanel, ownerIds),
            hasActiveListing ? RefreshSignal.ForAllTraders(RefreshResource.PetLifecycle)
                : RefreshSignal.ForTraders(RefreshResource.PetLifecycle, ownerIds),
            hasActiveListing ? RefreshSignal.ForAllTraders(RefreshResource.PetAnalysis)
                : RefreshSignal.ForTraders(RefreshResource.PetAnalysis, ownerIds),
        };
        if (hasActiveListing)
        {
            signals.Add(RefreshSignal.ForAllTraders(RefreshResource.MarketView));
        }
        if (leaderboardChanged)
        {
            signals.Add(RefreshSignal.ForAllTraders(RefreshResource.Leaderboard));
        }
        return signals.ToArray();
    }

    internal void Publish(RefreshSignal[] signals)
    {
        if (signals.Length > 0)
        {
            publisher.PublishCommitted(signals);
        }
    }
}

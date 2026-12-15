using Microsoft.EntityFrameworkCore;
using TradingPets.Api.Persistence;
using TradingPets.Api.ReferenceData;

namespace TradingPets.Api.Pets;

internal sealed class PetExpiryCheck(TradingPetsDbContext database, PetLifecycleSnapshots snapshots,
    ValuationRefresh refresh)
{
    // Match the Julian year used by PetLifecycleSnapshots when scheduling a wake-up.
    // The snapshots themselves determine whether an expiry changed.
    private const long TicksPerYear = TimeSpan.TicksPerDay * 1461 / 4;

    internal async Task<(DateTimeOffset ObservedAt, DateTimeOffset? NextExpiry)> RunAsync(
        DateTimeOffset previousCheck, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var pets = await (from pet in database.Set<Pet>()
                          join breed in database.Set<Breed>() on pet.BreedId equals breed.Id
                          select new { Pet = pet, Breed = breed }).ToListAsync(cancellationToken);
        var observedAt = DateTimeOffset.UtcNow;
        DateTimeOffset? nextExpiry = null;
        var changed = new List<PetLifecycleSnapshot>();
        var leaderboardChanged = false;

        foreach (var entry in pets)
        {
            var expiryTicks = entry.Pet.CreatedAt.UtcTicks + entry.Breed.LifespanYears * TicksPerYear;
            if (expiryTicks <= previousCheck.UtcTicks || expiryTicks > DateTimeOffset.MaxValue.UtcTicks)
            {
                continue;
            }
            if (expiryTicks > observedAt.UtcTicks)
            {
                var expiry = new DateTimeOffset(expiryTicks, TimeSpan.Zero);
                if (nextExpiry is null || expiry < nextExpiry)
                {
                    nextExpiry = expiry;
                }
                continue;
            }

            var before = (await snapshots.GetAsync(entry.Pet.Id, previousCheck, cancellationToken))!;
            var after = (await snapshots.GetAsync(entry.Pet.Id, observedAt, cancellationToken))!;
            if (!before.Expired && after.Expired)
            {
                changed.Add(after);
                leaderboardChanged |= before.IntrinsicValue != after.IntrinsicValue;
            }
        }

        var signals = await refresh.SelectAsync(changed, leaderboardChanged, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        refresh.Publish(signals);
        return (observedAt, nextExpiry);
    }
}

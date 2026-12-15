using Microsoft.EntityFrameworkCore;
using TradingPets.Api.Persistence;
using TradingPets.Api.ReferenceData;
using TradingPets.Api.ValuationScheduling;

namespace TradingPets.Api.Pets;

internal sealed class PetValuationJob(TradingPetsDbContext database, PetLifecycleSnapshots snapshots,
    ValuationRefresh refresh) : IValuationJob
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var pets = await database.Set<Pet>().ToListAsync(cancellationToken);
        await database.Set<Breed>().LoadAsync(cancellationToken);
        var observedAt = DateTimeOffset.UtcNow;
        var changed = new List<PetLifecycleSnapshot>();
        var leaderboardChanged = false;

        foreach (var pet in pets)
        {
            var before = (await snapshots.GetAsync(pet.Id, observedAt, cancellationToken))!;
            pet.ApplyValuationAdjustment(Adjustment(), Adjustment());
            if (before.Health == pet.Health && before.Desirability == pet.Desirability)
            {
                continue;
            }

            var after = (await snapshots.GetAsync(pet.Id, observedAt, cancellationToken))!;
            changed.Add(after);
            leaderboardChanged |= before.IntrinsicValue != after.IntrinsicValue;
        }

        var signals = await refresh.SelectAsync(changed, leaderboardChanged, cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        refresh.Publish(signals);
    }

    private static decimal Adjustment() => (decimal)Random.Shared.NextDouble() * 0.10m - 0.05m;
}

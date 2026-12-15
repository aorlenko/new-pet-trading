using Microsoft.EntityFrameworkCore;
using TradingPets.Api.Persistence;
using TradingPets.Api.ReferenceData;

namespace TradingPets.Api.Pets;

public sealed record PetLifecycleSnapshot(
    string PetId, string BreedId, string OwnerId, DateTimeOffset CreatedAt,
    decimal AgeYears, int LifespanYears, decimal Health, decimal Desirability, decimal IntrinsicValue, bool Expired);

/// <summary>Reads pet fundamentals as of one observation time, including changes staged in the caller's scope.</summary>
public sealed class PetLifecycleSnapshots(TradingPetsDbContext database)
{
    // Use a fixed Julian year so age is continuous across calendar and leap-year boundaries.
    private const decimal TicksPerYear = TimeSpan.TicksPerDay * 365.25m;

    public async Task<PetLifecycleSnapshot?> GetAsync(string petId, DateTimeOffset observedAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(petId);
        var pet = await database.Set<Pet>().FindAsync([petId], cancellationToken);
        if (pet is null || database.Entry(pet).State == EntityState.Deleted)
        {
            return null;
        }

        var breed = await database.Set<Breed>().FindAsync([pet.BreedId], cancellationToken)
            ?? throw new InvalidOperationException("The pet's breed is missing from the dictionary.");
        var ageYears = Math.Max(0m, (observedAt - pet.CreatedAt).Ticks / TicksPerYear);
        var expired = ageYears >= breed.LifespanYears;
        var intrinsicValue = expired ? 0m : decimal.Round(
            breed.RetailPrice * (pet.Health / 100m) * (pet.Desirability / 10m) * (1m - ageYears / breed.LifespanYears),
            2, MidpointRounding.AwayFromZero);

        return new PetLifecycleSnapshot(pet.Id, pet.BreedId, pet.OwnerId, pet.CreatedAt, ageYears,
            breed.LifespanYears, pet.Health, pet.Desirability, intrinsicValue, expired);
    }
}

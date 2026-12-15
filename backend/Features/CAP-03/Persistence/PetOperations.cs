using Microsoft.EntityFrameworkCore;
using TradingPets.Api.Persistence;
using TradingPets.Api.ReferenceData;

namespace TradingPets.Api.Pets;

/// <summary>Stages pet changes in the caller's scoped transaction and change tracker.</summary>
public sealed class PetOperations(TradingPetsDbContext database)
{
    public async Task<Pet> CreateAsync(string breedId, string ownerId, DateTimeOffset createdAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(breedId);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        RequireTransaction();

        var breed = await database.Set<Breed>().FindAsync([breedId], cancellationToken)
            ?? throw new InvalidOperationException("The breed does not exist in the dictionary.");
        var pet = new Pet(Guid.NewGuid().ToString("N"), breed.Id, ownerId, createdAt.ToUniversalTime(),
            breed.InitialHealth, breed.InitialDesirability);
        database.Add(pet);
        return pet;
    }

    public async Task<bool> TryTransferAsync(string petId, string expectedOwnerId, string newOwnerId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(petId);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedOwnerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(newOwnerId);
        RequireTransaction();

        var pet = await database.Set<Pet>().FindAsync([petId], cancellationToken);
        if (pet is null || pet.OwnerId != expectedOwnerId || database.Entry(pet).State == EntityState.Deleted)
        {
            return false;
        }

        pet.TransferTo(newOwnerId);
        return true;
    }

    private void RequireTransaction()
    {
        if (database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Pet operations require a caller-owned transaction.");
        }
    }
}

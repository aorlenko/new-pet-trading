using Microsoft.EntityFrameworkCore;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Persistence;

namespace TradingPets.Api.ReferenceData;

internal sealed class SeedBreedDictionary(TradingPetsDbContext database) : IBackendStartupTask
{
    public int Order => 0;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.BeginTransactionAsync(cancellationToken);
        var breeds = database.Set<Breed>();
        var supply = database.Set<BreedSupply>();
        var existingBreeds = await breeds.Select(breed => breed.Id).ToHashSetAsync(cancellationToken);
        var existingSupply = await supply.Select(stock => stock.BreedId).ToHashSetAsync(cancellationToken);

        foreach (var breed in BreedDictionaryV1.CreateBreeds())
        {
            if (!existingBreeds.Contains(breed.Id))
            {
                breeds.Add(breed);
            }

            if (!existingSupply.Contains(breed.Id))
            {
                supply.Add(new BreedSupply(breed.Id, BreedDictionaryV1.InitialSupply));
            }
        }

        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

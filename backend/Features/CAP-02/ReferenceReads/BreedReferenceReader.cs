using Microsoft.EntityFrameworkCore;
using TradingPets.Api.Persistence;
using TradingPets.Api.ReferenceData;

namespace TradingPets.Api.NewPets;

public sealed class BreedReferenceReader(TradingPetsDbContext database)
{
    public Task<Breed?> FindBreedByNameAsync(string name, CancellationToken cancellationToken) =>
        database.Set<Breed>().AsNoTracking()
            .SingleOrDefaultAsync(breed => breed.Name == name, cancellationToken);

    public Task<int?> GetRemainingStockAsync(string breedId, CancellationToken cancellationToken) =>
        database.Set<BreedSupply>()
            .Where(supply => supply.BreedId == breedId)
            .Select(supply => (int?)supply.Remaining)
            .SingleOrDefaultAsync(cancellationToken);

    internal Task<DictionaryEntry[]> ReadDictionaryAsync(CancellationToken cancellationToken) =>
        database.Set<Breed>()
            .OrderBy(breed => breed.Id)
            .Select(breed => new DictionaryEntry(
                breed.Id, breed.Type, breed.Name, breed.LifespanYears, breed.InitialDesirability,
                breed.MaintenanceCost, breed.InitialHealth, breed.InitialAgeYears, breed.RetailPrice))
            .ToArrayAsync(cancellationToken);

    internal Task<SupplyEntry[]> ReadSupplyAsync(CancellationToken cancellationToken) =>
        (from breed in database.Set<Breed>()
         join supply in database.Set<BreedSupply>() on breed.Id equals supply.BreedId
         orderby breed.Id
         select new SupplyEntry(breed.Id, breed.Name, supply.Remaining))
        .ToArrayAsync(cancellationToken);

    internal sealed record DictionaryEntry(
        string BreedId, string Type, string Breed, int LifespanYears, int StartingDesirability,
        decimal MaintenanceCost, int StartingHealthPercent, int StartingAgeYears, decimal FixedRetailPrice);

    internal sealed record SupplyEntry(string BreedId, string Breed, int NewSupplyCount);
}

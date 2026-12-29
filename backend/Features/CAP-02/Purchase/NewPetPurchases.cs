using Microsoft.EntityFrameworkCore;
using TradingPets.Api.Accounts;
using TradingPets.Api.Persistence;
using TradingPets.Api.Pets;
using TradingPets.Api.ReferenceData;
using TradingPets.Api.Refresh;

namespace TradingPets.Api.NewPets;

internal sealed class NewPetPurchases(
    TradingPetsDbContext database,
    BreedReferenceReader breeds,
    TraderCashOperations cashOperations,
    PetOperations petOperations,
    PetLifecycleSnapshots lifecycle,
    IRefreshPublisher refresh,
    ILogger<NewPetPurchases> logger)
{
    public async Task<IResult> ExecuteAsync(
        string traderId, IReadOnlyDictionary<string, decimal> quantities, CancellationToken cancellationToken)
    {
        var orders = new List<BreedOrder>(quantities.Count);
        foreach (var (name, quantity) in quantities)
        {
            var breed = await breeds.FindBreedByNameAsync(name, cancellationToken);
            if (breed is null)
            {
                return NewPetPurchaseFeature.InvalidRequest();
            }

            orders.Add(new BreedOrder(breed, quantity));
        }

        var totalRetailPrice = orders.Sum(order => order.Breed.RetailPrice * order.Quantity);
        // SQLite's non-deferred transaction serializes writers before cash or stock is read.
        await using var transaction = await database.BeginTransactionAsync(cancellationToken);
        var breedIds = orders.Select(order => order.Breed.Id).ToArray();
        var stock = await database.Set<BreedSupply>()
            .Where(supply => breedIds.Contains(supply.BreedId))
            .ToDictionaryAsync(supply => supply.BreedId, cancellationToken);
        var shortfalls = orders
            .Where(order => order.Quantity > stock[order.Breed.Id].Remaining)
            .Select(order => new
            {
                breed = order.Breed.Name,
                requestedQuantity = order.Quantity,
                newSupplyCount = stock[order.Breed.Id].Remaining,
            })
            .ToArray();
        var account = await database.Set<TraderCashPosition>().SingleAsync(
            account => account.TraderId == traderId, cancellationToken);
        var availableCash = account.AvailableCash;
        if (shortfalls.Length > 0 && availableCash < totalRetailPrice)
        {
            return TypedResults.Conflict(new
            {
                code = "insufficient_new_supply_and_available_cash", availableCash, totalRetailPrice, shortfalls,
            });
        }

        if (shortfalls.Length > 0)
        {
            return TypedResults.Conflict(new { code = "insufficient_new_supply", shortfalls });
        }

        if (!await cashOperations.TryDebitAsync(traderId, totalRetailPrice, cancellationToken))
        {
            return TypedResults.Conflict(new { code = "insufficient_available_cash", availableCash, totalRetailPrice });
        }

        var createdAt = DateTimeOffset.UtcNow;
        var pets = new List<PurchasedPet>();
        var supplies = new List<BreedReferenceReader.SupplyEntry>();
        foreach (var (breed, quantity) in orders)
        {
            var units = (int)quantity;
            var supply = stock[breed.Id];
            supply.Remaining -= units;
            supplies.Add(new BreedReferenceReader.SupplyEntry(breed.Id, breed.Name, supply.Remaining));

            for (var unit = 0; unit < units; unit++)
            {
                var pet = await petOperations.CreateAsync(breed.Id, traderId, createdAt, cancellationToken);
                var snapshot = (await lifecycle.GetAsync(pet.Id, createdAt, cancellationToken))!;
                pets.Add(new PurchasedPet(
                    snapshot.PetId, breed.Name, snapshot.AgeYears, snapshot.Health, snapshot.Desirability,
                    snapshot.IntrinsicValue, null));
            }
        }

        await database.SaveChangesAsync(cancellationToken);
        // Finish formatting the receipt while a failure can still roll back the debit.
        var receipt = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
            new { totalRetailPrice, availableCash = account.AvailableCash, pets, supplies },
            System.Text.Json.JsonSerializerOptions.Web);
        await transaction.CommitAsync(cancellationToken);

        Publish(RefreshSignal.ForAllTraders(RefreshResource.NewSupply),
            RefreshSignal.ForAllTraders(RefreshResource.MarketView),
            RefreshSignal.ForAllTraders(RefreshResource.Leaderboard));
        Publish(RefreshSignal.ForTraders(RefreshResource.TraderPanel, traderId));
        return TypedResults.Bytes(receipt, "application/json");
    }

    private void Publish(params RefreshSignal[] signals)
    {
        try
        {
            refresh.PublishCommitted(signals);
        }
        catch (Exception error)
        {
            // A notification failure cannot undo the sale or invalidate its receipt.
            logger.LogWarning(error, "Could not publish refresh after a committed purchase");
        }
    }

    private sealed record BreedOrder(Breed Breed, decimal Quantity);

    private sealed record PurchasedPet(
        string PetId, string Breed, decimal AgeYears, decimal HealthPercent, decimal Desirability,
        decimal IntrinsicValue, decimal? MostRecentSecondaryMarketTradePrice);
}

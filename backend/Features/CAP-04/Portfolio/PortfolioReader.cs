using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TradingPets.Api.Accounts;
using TradingPets.Api.Bids;
using TradingPets.Api.Listings;
using TradingPets.Api.Persistence;
using TradingPets.Api.Pets;

namespace TradingPets.Api.Portfolio;

public sealed class PortfolioReader(
    TradingPetsDbContext database,
    PetLifecycleSnapshots lifecycle,
    ListingOperations listings)
{
    /// <summary>Returns the portfolio total for use by the leaderboard.</summary>
    public async Task<decimal> GetTotalAsync(string traderId, CancellationToken cancellationToken = default) =>
        (await ReadPanelAsync(traderId, cancellationToken)).TotalPortfolioValue;

    internal async Task<TraderPanel> ReadPanelAsync(string traderId, CancellationToken cancellationToken)
    {
        await using var transaction = database.Database.CurrentTransaction is null
            ? await database.BeginTransactionAsync(cancellationToken)
            : null;
        var observedAt = DateTimeOffset.UtcNow;
        var cash = await database.Set<TraderCashPosition>()
            .Where(account => account.TraderId == traderId)
            .Select(account => new { account.AvailableCash, account.LockedCash })
            .SingleAsync(cancellationToken);

        var ownedListings = listings.ActiveListings().Where(listing => listing.SellerId == traderId);
        var holdings = await (
            from pet in database.Set<Pet>()
            where pet.OwnerId == traderId
            join listing in ownedListings on pet.Id equals listing.PetId into matchingListings
            from listing in matchingListings.DefaultIfEmpty()
            orderby pet.Id
            select new
            {
                PetId = pet.Id,
                ListingId = (string?)listing.ListingId,
                AskingPrice = (decimal?)listing.AskingPrice,
                ActiveBid = database.Set<Bid>().Where(bid => bid.PetId == pet.Id && bid.Status == BidStatus.Active)
                    .Select(bid => (decimal?)bid.Amount).FirstOrDefault(),
                TradePrice = database.Set<PetTradePrice>().Where(trade => trade.PetId == pet.Id)
                    .Select(trade => (decimal?)trade.Price).FirstOrDefault(),
            }).ToArrayAsync(cancellationToken);

        var inventory = new List<InventoryPet>(holdings.Length);
        var total = cash.AvailableCash + cash.LockedCash;
        foreach (var holding in holdings)
        {
            var pet = await lifecycle.GetAsync(holding.PetId, observedAt, cancellationToken)
                ?? throw new InvalidOperationException("The owned pet is missing from the portfolio snapshot.");
            var marketValue = holding.ActiveBid ?? holding.TradePrice ?? (pet.Expired ? 0m : pet.IntrinsicValue);
            var activeListing = holding.ListingId is { } listingId && holding.AskingPrice is { } askingPrice
                ? new OwnedPetListing(listingId, askingPrice)
                : null;
            var publicLifecycle = new InventoryLifecycle(pet.PetId, pet.BreedId, pet.AgeYears, pet.LifespanYears,
                pet.Health, pet.Desirability, pet.IntrinsicValue, pet.Expired);
            inventory.Add(new InventoryPet(publicLifecycle, marketValue, activeListing));
            total += marketValue;
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return new TraderPanel(inventory, cash.AvailableCash, cash.LockedCash, total);
    }
}

internal sealed record TraderPanel(
    IReadOnlyList<InventoryPet> Inventory, decimal AvailableCash, decimal LockedCash, decimal TotalPortfolioValue);

internal sealed record InventoryPet(
    InventoryLifecycle Lifecycle, decimal MarketValue,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] OwnedPetListing? ActiveListing);

internal sealed record InventoryLifecycle(
    string PetId, string BreedId, decimal AgeYears, int LifespanYears, decimal Health,
    decimal Desirability, decimal IntrinsicValue, bool Expired);

internal sealed record OwnedPetListing(string ListingId, decimal AskingPrice);

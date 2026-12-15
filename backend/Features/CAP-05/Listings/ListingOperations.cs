using Microsoft.EntityFrameworkCore;
using TradingPets.Api.Persistence;

namespace TradingPets.Api.Listings;

public sealed class ListingOperations(TradingPetsDbContext database)
{
    public IQueryable<Listing> ActiveListings() =>
        database.Set<Listing>().AsNoTracking().Where(listing => listing.IsActive);

    /// <summary>Looks up a specific listing, including closed listings.</summary>
    public Task<Listing?> FindAsync(string listingId, CancellationToken cancellationToken = default) =>
        database.Set<Listing>().AsNoTracking()
            .SingleOrDefaultAsync(listing => listing.ListingId == listingId, cancellationToken);

    /// <summary>
    /// Closes the specified active listing within the caller's transaction.
    /// The caller validates authorization, commits its changes and publishes any post-commit refreshes.
    /// </summary>
    public async Task<bool> TryCloseAsync(string listingId, CancellationToken cancellationToken = default)
    {
        if (database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Closing a listing requires a caller-owned transaction.");
        }

        var closed = await ActiveListings().Where(listing => listing.ListingId == listingId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(listing => listing.IsActive, false), cancellationToken);
        return closed == 1;
    }
}

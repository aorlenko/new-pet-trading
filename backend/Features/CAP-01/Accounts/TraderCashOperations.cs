using TradingPets.Api.Persistence;

namespace TradingPets.Api.Accounts;

/// <summary>Stages cash changes in the caller's scoped transaction and change tracker.</summary>
public sealed class TraderCashOperations(TradingPetsDbContext database)
{
    public async Task<bool> TryDebitAsync(string traderId, decimal amount, CancellationToken cancellationToken = default)
    {
        RequireCashOperation(amount);
        var account = await FindAccountAsync(traderId, cancellationToken);
        return account.TryDebit(amount);
    }

    public async Task<bool> TryLockAsync(string traderId, decimal amount, CancellationToken cancellationToken = default)
    {
        RequireCashOperation(amount);
        var account = await FindAccountAsync(traderId, cancellationToken);
        return account.TryLock(amount);
    }

    public async Task<bool> TryReleaseAsync(string traderId, decimal amount, CancellationToken cancellationToken = default)
    {
        RequireCashOperation(amount);
        var account = await FindAccountAsync(traderId, cancellationToken);
        return account.TryRelease(amount);
    }

    public async Task<bool> TrySettleAsync(string buyerId, string sellerId, decimal amount,
        CancellationToken cancellationToken = default)
    {
        RequireCashOperation(amount);
        if (buyerId == sellerId)
        {
            throw new ArgumentException("Buyer and seller must be different Traders.", nameof(sellerId));
        }

        var buyer = await FindAccountAsync(buyerId, cancellationToken);
        var seller = await FindAccountAsync(sellerId, cancellationToken);
        return buyer.TrySettleTo(seller, amount);
    }

    private async Task<TraderCashPosition> FindAccountAsync(string traderId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(traderId);
        return await database.Set<TraderCashPosition>().FindAsync([traderId], cancellationToken)
            ?? throw new InvalidOperationException("The Trader has no cash position.");
    }

    private void RequireCashOperation(decimal amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        if (database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Cash operations require a caller-owned transaction.");
        }
    }
}

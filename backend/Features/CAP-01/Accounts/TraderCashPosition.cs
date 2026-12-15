namespace TradingPets.Api.Accounts;

public sealed class TraderCashPosition
{
    internal TraderCashPosition(string traderId, decimal availableCash)
    {
        TraderId = traderId;
        AvailableCash = availableCash;
    }

    public string TraderId { get; }
    public decimal AvailableCash { get; private set; }
    public decimal LockedCash { get; private set; }

    internal bool TryDebit(decimal amount)
    {
        if (amount > AvailableCash)
        {
            return false;
        }

        AvailableCash -= amount;
        return true;
    }

    internal bool TryLock(decimal amount)
    {
        if (amount > AvailableCash)
        {
            return false;
        }

        var lockedCash = LockedCash + amount;
        AvailableCash -= amount;
        LockedCash = lockedCash;
        return true;
    }

    internal bool TryRelease(decimal amount)
    {
        if (amount > LockedCash)
        {
            return false;
        }

        var availableCash = AvailableCash + amount;
        LockedCash -= amount;
        AvailableCash = availableCash;
        return true;
    }

    internal bool TrySettleTo(TraderCashPosition seller, decimal amount)
    {
        if (amount > LockedCash)
        {
            return false;
        }

        var sellerCash = seller.AvailableCash + amount;
        LockedCash -= amount;
        seller.AvailableCash = sellerCash;
        return true;
    }
}

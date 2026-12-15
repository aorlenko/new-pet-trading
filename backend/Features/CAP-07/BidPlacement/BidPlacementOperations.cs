using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TradingPets.Api.Accounts;
using TradingPets.Api.Identity;
using TradingPets.Api.Listings;
using TradingPets.Api.Notifications;
using TradingPets.Api.Persistence;
using TradingPets.Api.Pets;
using TradingPets.Api.ReferenceData;
using TradingPets.Api.Refresh;

namespace TradingPets.Api.Bids;

public sealed record BidRequest(string ListingId, decimal Amount);
public sealed record BidPlacementError(int Status, string Code, string Message, int? BidIndex = null);
public sealed record BidPlacementChange(Bid Bid, IReadOnlyList<RefreshSignal> RefreshSignals);

public sealed class BidPlacementOperations(
    TradingPetsDbContext database,
    ListingOperations listings,
    TraderCashOperations cash,
    BidNoticeWriter notices,
    PetLifecycleSnapshots lifecycle)
{
    internal static readonly BidPlacementError ListingNotFound = new(404, "listing_not_found", "The listing was not found.");
    internal static readonly BidPlacementError ListingInactive = new(409, "listing_inactive", "This listing is no longer active.");
    internal static readonly BidPlacementError InvalidRequest =
        new(400, "invalid_request", "Provide a valid request with a nonnegative amount for each bid.");
    private static readonly BidPlacementError InsufficientCash =
        new(422, "insufficient_available_cash", "This bid exceeds your available cash.");

    internal async Task<(BidPlacementChange? Change, BidPlacementError? Error)> PlaceAsync(
        TraderIdentity buyer, BidRequest request, CancellationToken cancellationToken)
    {
        RequireTransaction();
        var (entry, error) = await InspectAsync(buyer, request, cancellationToken);
        if (error is not null)
        {
            return (null, error);
        }

        var candidate = entry!;
        if (request.Amount > await AvailableCashAsync(buyer, cancellationToken))
        {
            return (RecordRejection(buyer, candidate, "insufficient available cash"), InsufficientCash);
        }

        if (candidate.Incumbent?.Amount == request.Amount)
        {
            return (null, EqualBid(request.Amount));
        }

        if (candidate.Incumbent?.Amount > request.Amount)
        {
            return (RecordRejection(buyer, candidate, "below active bid"), null);
        }

        return (await ApplyHighestAsync(buyer, candidate, cancellationToken), null);
    }

    /// <summary>Validates every entry and the combined cash requirement before staging any changes.</summary>
    public async Task<(ValidatedBatch? Batch, BidPlacementError? Error)> ValidateBatchAsync(
        TraderIdentity buyer, IReadOnlyList<BidRequest> requests, CancellationToken cancellationToken = default)
    {
        var transactionId = RequireTransaction();
        var invalidBatch = new BidPlacementError(400, "invalid_batch", "Provide at least two bids for distinct listed pets.");
        if (requests.Count < 2)
        {
            return (null, invalidBatch);
        }

        var entries = new List<Entry>(requests.Count);
        var pets = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < requests.Count; index++)
        {
            var (entry, error) = await InspectAsync(buyer, requests[index], cancellationToken);
            if (error is not null)
            {
                return (null, error with { BidIndex = index });
            }

            var candidate = entry!;
            if (!pets.Add(candidate.Listing.PetId))
            {
                return (null, invalidBatch);
            }

            if (candidate.Incumbent?.Amount == candidate.Amount)
            {
                return (null, EqualBid(candidate.Amount) with { BidIndex = index });
            }

            if (candidate.Incumbent?.Amount > candidate.Amount)
            {
                return (null, new(409, "below_active_bid", "This bid is below its active bid.", index));
            }

            entries.Add(candidate);
        }

        var remainingCash = await AvailableCashAsync(buyer, cancellationToken);
        foreach (var entry in entries)
        {
            if (entry.Amount > remainingCash)
            {
                return (null, InsufficientCash with { Message = "The combined amount exceeds your available cash." });
            }

            remainingCash -= entry.Amount;
        }

        return (new ValidatedBatch(transactionId, buyer, entries), null);
    }

    /// <summary>Applies a validated batch once in its original transaction. The caller saves, commits and publishes.</summary>
    public async Task<IReadOnlyList<BidPlacementChange>> ApplyBatchAsync(
        ValidatedBatch batch, CancellationToken cancellationToken = default)
    {
        if (batch.TransactionId != RequireTransaction() || batch.Applied)
        {
            throw new InvalidOperationException("Apply a validated batch once, in its original transaction.");
        }

        batch.Applied = true;
        var changes = new List<BidPlacementChange>(batch.Entries.Count);
        foreach (var entry in batch.Entries)
        {
            changes.Add(await ApplyHighestAsync(batch.Buyer, entry, cancellationToken));
        }

        return changes;
    }

    public Task<Bid?> FindActiveAsync(string listingId, CancellationToken cancellationToken = default) =>
        database.Set<Bid>().AsNoTracking().SingleOrDefaultAsync(
            bid => bid.ListingId == listingId && bid.Status == BidStatus.Active, cancellationToken);

    /// <summary>
    /// Closes an active bid and its lock in the caller's transaction, including after the listing has been closed.
    /// Supply the expected bid ID for an individual decision. The caller authorizes the operation,
    /// stages other decision effects, saves, commits and publishes.
    /// </summary>
    public async Task<Bid?> ReleaseActiveAsync(string listingId, BidStatus outcome, string? reason = null,
        string? expectedBidId = null, CancellationToken cancellationToken = default)
    {
        RequireTransaction();
        if (outcome is not (BidStatus.Rejected or BidStatus.Withdrawn or BidStatus.Settled))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome));
        }

        var active = await FindActiveAsync(listingId, cancellationToken);
        if (active is null || (expectedBidId is not null && active.BidId != expectedBidId))
        {
            return null;
        }

        await CloseBidAsync(active, outcome, reason, cancellationToken);
        if (outcome == BidStatus.Settled)
        {
            var listing = await listings.FindAsync(listingId, cancellationToken)
                ?? throw new InvalidOperationException("The settled bid must reference a listing.");
            if (active.Amount > 0 && !await cash.TrySettleAsync(active.BuyerId, listing.SellerId, active.Amount, cancellationToken))
            {
                throw new InvalidOperationException("The active bid's cash lock could not be settled.");
            }
        }
        else
        {
            await ReleaseCashAsync(active, cancellationToken);
        }

        return active;
    }

    private async Task<(Entry? Entry, BidPlacementError? Error)> InspectAsync(
        TraderIdentity buyer, BidRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ListingId) || request.Amount < 0)
        {
            return (null, InvalidRequest);
        }

        var listing = await listings.FindAsync(request.ListingId, cancellationToken);
        if (listing is null)
        {
            return (null, ListingNotFound);
        }

        if (!listing.IsActive)
        {
            return (null, ListingInactive);
        }

        var pet = await (
            from petRow in database.Set<Pet>()
            join breed in database.Set<Breed>() on petRow.BreedId equals breed.Id
            where petRow.Id == listing.PetId
            select new { petRow.OwnerId, Breed = breed.Name }).SingleAsync(cancellationToken);
        if (pet.OwnerId == buyer.TraderId || listing.SellerId == buyer.TraderId)
        {
            return (null, new(403, "own_pet", "You cannot bid on your own pet."));
        }

        if (pet.OwnerId != listing.SellerId)
        {
            return (null, ListingInactive);
        }

        var incumbent = await FindActiveAsync(listing.ListingId, cancellationToken);
        return (new(listing, pet.Breed, request.Amount, incumbent), null);
    }

    private Task<decimal> AvailableCashAsync(TraderIdentity buyer, CancellationToken cancellationToken) =>
        database.Set<TraderCashPosition>().Where(account => account.TraderId == buyer.TraderId)
            .Select(account => account.AvailableCash).SingleAsync(cancellationToken);

    private async Task<BidPlacementChange> ApplyHighestAsync(
        TraderIdentity buyer, Entry entry, CancellationToken cancellationToken)
    {
        if (entry.Amount > 0 && !await cash.TryLockAsync(buyer.TraderId, entry.Amount, cancellationToken))
        {
            throw new InvalidOperationException("The validated bid's cash could not be locked.");
        }

        var seller = Trader(entry.Listing.SellerId);
        var now = DateTimeOffset.UtcNow;
        var cashRecipients = new List<string>();
        if (entry.Amount > 0)
        {
            cashRecipients.Add(buyer.TraderId);
        }

        var recipients = new List<string> { buyer.TraderId };
        var noticeRecipients = new List<string>();
        if (entry.Incumbent is { } incumbent)
        {
            await CloseBidAsync(incumbent, BidStatus.Outbid, null, cancellationToken);
            await ReleaseCashAsync(incumbent, cancellationToken);
            if (incumbent.Amount > 0)
            {
                cashRecipients.Add(incumbent.BuyerId);
            }

            recipients.Add(incumbent.BuyerId);
            if (incumbent.BuyerId == buyer.TraderId)
            {
                AppendPrivateNotice(entry, buyer, buyer, incumbent.Amount, now, "bidOutbid",
                    $"Your {Money(incumbent.Amount)} bid on the {entry.Breed} was replaced by your higher bid.");
                noticeRecipients.Add(buyer.TraderId);
            }
            else
            {
                noticeRecipients.AddRange(notices.Append(new(BidNoticeOutcome.Outbid, entry.Listing.PetId,
                    entry.Breed, incumbent.Amount, seller, Trader(incumbent.BuyerId), now, buyer)));
            }
        }

        var bid = AddBid(buyer, entry, BidStatus.Active);
        noticeRecipients.AddRange(notices.Append(new(BidNoticeOutcome.NewHighest, bid.PetId,
            entry.Breed, bid.Amount, seller, buyer, now)));
        var signals = new List<RefreshSignal>
        {
            RefreshSignal.ForTraders(RefreshResource.SellerActiveBid, seller.TraderId),
            RefreshSignal.ForTraders(RefreshResource.OwnBids, recipients.ToArray()),
            RefreshSignal.ForTraders(RefreshResource.Notifications, noticeRecipients.ToArray()),
        };
        if (cashRecipients.Count > 0)
        {
            signals.Add(RefreshSignal.ForTraders(RefreshResource.TraderPanel, cashRecipients.ToArray()));
        }

        if (bid.Amount != (entry.Incumbent?.Amount ?? await ReadUnbidValueAsync(bid.PetId, now, cancellationToken)))
        {
            signals.Add(RefreshSignal.ForAllTraders(RefreshResource.Leaderboard));
        }

        return new(bid, signals);
    }

    private async Task<decimal> ReadUnbidValueAsync(string petId, DateTimeOffset observedAt,
        CancellationToken cancellationToken)
    {
        var tradePrice = await database.Set<PetTradePrice>().Where(price => price.PetId == petId)
            .Select(price => (decimal?)price.Price).SingleOrDefaultAsync(cancellationToken);
        if (tradePrice is { } lastPrice)
        {
            return lastPrice;
        }

        var pet = await lifecycle.GetAsync(petId, observedAt, cancellationToken)
            ?? throw new InvalidOperationException("The listed pet is missing from the portfolio.");
        return pet.IntrinsicValue;
    }

    private BidPlacementChange RecordRejection(TraderIdentity buyer, Entry entry, string reason)
    {
        var bid = AddBid(buyer, entry, BidStatus.Rejected, reason);
        // The private feed's seller-rejection event describes a seller decision. This rejection is automatic.
        AppendPrivateNotice(entry, buyer, Trader(entry.Listing.SellerId), bid.Amount, DateTimeOffset.UtcNow,
            "bidRejected", $"Your {Money(bid.Amount)} bid on the {entry.Breed} was rejected: {reason}.");
        return new(bid,
        [
            RefreshSignal.ForTraders(RefreshResource.OwnBids, buyer.TraderId),
            RefreshSignal.ForTraders(RefreshResource.Notifications, buyer.TraderId),
        ]);
    }

    private Bid AddBid(TraderIdentity buyer, Entry entry, BidStatus status, string? reason = null)
    {
        var bid = new Bid
        {
            BidId = Guid.NewGuid().ToString("N"),
            ListingId = entry.Listing.ListingId,
            PetId = entry.Listing.PetId,
            BuyerId = buyer.TraderId,
            Amount = entry.Amount,
            Status = status,
            Reason = reason,
        };
        database.Add(bid);
        return bid;
    }

    private void AppendPrivateNotice(Entry entry, TraderIdentity recipient, TraderIdentity counterparty,
        decimal amount, DateTimeOffset now, string kind, string message)
    {
        database.Add(new BidNotice
        {
            NotificationId = Guid.NewGuid().ToString("N"),
            RecipientId = recipient.TraderId,
            OccurredAtUtcTicks = now.UtcTicks,
            Kind = kind,
            PetId = entry.Listing.PetId,
            Breed = entry.Breed,
            Price = amount,
            Counterparty = counterparty.DisplayName,
            Message = message,
        });
    }

    private async Task CloseBidAsync(Bid bid, BidStatus outcome, string? reason, CancellationToken cancellationToken)
    {
        // Free the filtered unique key before a replacement insert is flushed by SaveChanges.
        var closed = await database.Set<Bid>().Where(row => row.BidId == bid.BidId && row.Status == BidStatus.Active)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Status, outcome)
                .SetProperty(row => row.Reason, reason), cancellationToken);
        if (closed != 1)
        {
            throw new InvalidOperationException("The active bid changed during the transaction.");
        }

        bid.Status = outcome;
        bid.Reason = reason;
    }

    private async Task ReleaseCashAsync(Bid bid, CancellationToken cancellationToken)
    {
        if (bid.Amount > 0 && !await cash.TryReleaseAsync(bid.BuyerId, bid.Amount, cancellationToken))
        {
            throw new InvalidOperationException("The active bid's cash lock could not be released.");
        }
    }

    private Guid RequireTransaction() => database.Database.CurrentTransaction?.TransactionId
        ?? throw new InvalidOperationException("Bid changes require a caller-owned transaction.");

    private static BidPlacementError EqualBid(decimal amount) =>
        new(409, "equal_to_active_bid", $"A {Money(amount)} bid is already active. Enter a higher amount.");

    private static string Money(decimal amount) => "$" + amount.ToString("0.############################", CultureInfo.InvariantCulture);

    internal static TraderIdentity Trader(string id) => ExerciseTraders.All.Single(trader => trader.TraderId == id);

    internal sealed record Entry(Listing Listing, string Breed, decimal Amount, Bid? Incumbent);

    public sealed class ValidatedBatch
    {
        internal ValidatedBatch(Guid transactionId, TraderIdentity buyer, IReadOnlyList<Entry> entries)
        {
            TransactionId = transactionId;
            Buyer = buyer;
            Entries = entries;
        }

        internal Guid TransactionId { get; }
        internal TraderIdentity Buyer { get; }
        internal IReadOnlyList<Entry> Entries { get; }
        internal bool Applied { get; set; }
    }
}

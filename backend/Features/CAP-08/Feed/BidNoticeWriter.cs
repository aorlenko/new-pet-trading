using System.Globalization;
using TradingPets.Api.Identity;
using TradingPets.Api.Persistence;

namespace TradingPets.Api.Notifications;

public enum BidNoticeOutcome
{
    NewHighest,
    Outbid,
    Accepted,
    Rejected,
    ListingWithdrawn,
    BidWithdrawn,
}

public sealed record BidNoticeEvent(
    BidNoticeOutcome Outcome,
    string PetId,
    string Breed,
    decimal Price,
    TraderIdentity Seller,
    TraderIdentity Bidder,
    DateTimeOffset OccurredAt,
    TraderIdentity? OutbidBy = null);

public sealed class BidNoticeWriter(TradingPetsDbContext database)
{
    /// <summary>
    /// Stages notices in the caller's context. Save them with the trade, then
    /// publish one recipient-scoped notifications selector after commit.
    /// </summary>
    public string[] Append(BidNoticeEvent bid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bid.PetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(bid.Breed);
        ArgumentOutOfRangeException.ThrowIfNegative(bid.Price);
        ValidateTrader(bid.Seller);
        ValidateTrader(bid.Bidder);
        if (bid.Seller.TraderId == bid.Bidder.TraderId)
        {
            throw new ArgumentException("Seller and bidder must be different Traders.", nameof(bid));
        }

        var seller = bid.Seller;
        var buyer = bid.Bidder;
        var breed = bid.Breed;
        var price = "$" + bid.Price.ToString("0.############################", CultureInfo.InvariantCulture);

        BidNotice[] notices = bid.Outcome switch
        {
            BidNoticeOutcome.NewHighest =>
            [
                Notice(seller, buyer, "bidReceived", $"{buyer.DisplayName} bid {price} on your {breed}."),
                Notice(buyer, seller, "bidHighest", $"Your {price} bid on {seller.DisplayName}'s {breed} is currently highest."),
            ],
            BidNoticeOutcome.Outbid =>
            [
                OutbidNotice(),
            ],
            BidNoticeOutcome.Accepted =>
            [
                Notice(seller, buyer, "bidAccepted", $"You accepted {buyer.DisplayName}'s {price} bid on your {breed}."),
                Notice(buyer, seller, "bidAccepted", $"{seller.DisplayName} accepted your {price} bid on the {breed}."),
            ],
            BidNoticeOutcome.Rejected =>
            [
                Notice(buyer, seller, "bidRejected", $"{seller.DisplayName} rejected your {price} bid on the {breed}."),
            ],
            BidNoticeOutcome.ListingWithdrawn =>
            [
                Notice(buyer, seller, "bidRejected", $"Your {price} bid on the {breed} was rejected because {seller.DisplayName} withdrew the listing."),
            ],
            BidNoticeOutcome.BidWithdrawn =>
            [
                Notice(seller, buyer, "bidWithdrawn", $"{buyer.DisplayName} withdrew their {price} bid on your {breed}."),
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(bid), "Unknown bid notice outcome."),
        };

        database.AddRange(notices);
        return notices.Select(notice => notice.RecipientId).ToArray();

        BidNotice OutbidNotice()
        {
            var replacementBidder = bid.OutbidBy;
            ArgumentNullException.ThrowIfNull(replacementBidder, nameof(bid.OutbidBy));
            ValidateTrader(replacementBidder);
            if (replacementBidder.TraderId == seller.TraderId || replacementBidder.TraderId == buyer.TraderId)
            {
                throw new ArgumentException("The replacement bidder must be a different Trader.", nameof(bid));
            }

            return Notice(buyer, replacementBidder, "bidOutbid",
                $"Your {price} bid on the {breed} was outbid by {replacementBidder.DisplayName}.");
        }

        BidNotice Notice(TraderIdentity recipient, TraderIdentity counterparty, string kind, string message) =>
            new()
            {
                NotificationId = Guid.NewGuid().ToString("N"),
                RecipientId = recipient.TraderId,
                OccurredAtUtcTicks = bid.OccurredAt.UtcTicks,
                Kind = kind,
                PetId = bid.PetId,
                Breed = bid.Breed,
                Price = bid.Price,
                Counterparty = counterparty.DisplayName,
                Message = message,
            };
    }

    private static void ValidateTrader(TraderIdentity trader)
    {
        ArgumentNullException.ThrowIfNull(trader);
        ArgumentException.ThrowIfNullOrWhiteSpace(trader.TraderId);
        ArgumentException.ThrowIfNullOrWhiteSpace(trader.DisplayName);
    }
}

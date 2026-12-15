namespace TradingPets.Api.Bids;

public enum BidStatus
{
    Active,
    Rejected,
    Withdrawn,
    Outbid,
    Settled,
}

public sealed class Bid
{
    public required string BidId { get; init; }
    public required string ListingId { get; init; }
    public required string PetId { get; init; }
    public required string BuyerId { get; init; }
    public required decimal Amount { get; init; }
    public BidStatus Status { get; internal set; }
    public string? Reason { get; internal set; }
}

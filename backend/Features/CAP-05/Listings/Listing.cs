namespace TradingPets.Api.Listings;

public sealed class Listing
{
    public required string ListingId { get; init; }
    public required string PetId { get; init; }
    public required string SellerId { get; init; }
    public required decimal AskingPrice { get; init; }
    public required DateTimeOffset ListedAt { get; init; }
    public bool IsActive { get; private set; } = true;
}

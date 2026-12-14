namespace TradingPets.Api.ReferenceData;

public sealed class BreedSupply(string breedId, int remaining)
{
    public string BreedId { get; private set; } = breedId;
    public int Remaining { get; set; } = remaining;
}

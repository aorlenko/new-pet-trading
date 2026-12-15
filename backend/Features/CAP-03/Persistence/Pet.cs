namespace TradingPets.Api.Pets;

public sealed class Pet
{
    internal Pet(string id, string breedId, string ownerId, DateTimeOffset createdAt, decimal health,
        decimal desirability)
    {
        Id = id;
        BreedId = breedId;
        OwnerId = ownerId;
        CreatedAt = createdAt;
        Health = health;
        Desirability = desirability;
    }

    public string Id { get; }
    public string BreedId { get; }
    public string OwnerId { get; private set; }
    public DateTimeOffset CreatedAt { get; }
    public decimal Health { get; private set; }
    public decimal Desirability { get; private set; }

    internal void TransferTo(string ownerId) => OwnerId = ownerId;

    /// <summary>Applies independently supplied signed fractions, such as 0.05 for a 5% increase.</summary>
    public void ApplyValuationAdjustment(decimal healthChange, decimal desirabilityChange)
    {
        const decimal limit = 0.05m;
        ArgumentOutOfRangeException.ThrowIfLessThan(healthChange, -limit);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(healthChange, limit);
        ArgumentOutOfRangeException.ThrowIfLessThan(desirabilityChange, -limit);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(desirabilityChange, limit);

        Health = Math.Clamp(Health * (1m + healthChange), 0m, 100m);
        Desirability = Math.Clamp(Desirability * (1m + desirabilityChange), 1m, 10m);
    }
}

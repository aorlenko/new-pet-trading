namespace TradingPets.Api.ReferenceData;

public sealed class Breed(
    string id, string type, string name, int lifespanYears,
    int initialDesirability, decimal maintenanceCost, decimal retailPrice)
{
    public string Id { get; private set; } = id;
    public string Type { get; private set; } = type;
    public string Name { get; private set; } = name;
    public int LifespanYears { get; private set; } = lifespanYears;
    public int InitialDesirability { get; private set; } = initialDesirability;
    public decimal MaintenanceCost { get; private set; } = maintenanceCost;
    public decimal RetailPrice { get; private set; } = retailPrice;
    public int InitialHealth { get; private set; } = 100;
    public int InitialAgeYears { get; private set; } = 0;
}

namespace TradingPets.Api.ReferenceData;

internal static class BreedDictionaryV1
{
    internal const int InitialSupply = 3;

    internal static Breed[] CreateBreeds() =>
    [
        new("labrador", "Dog", "Labrador", 12, 8, 5, 100),
        new("beagle", "Dog", "Beagle", 13, 7, 4, 90),
        new("poodle", "Dog", "Poodle", 14, 9, 6, 110),
        new("bulldog", "Dog", "Bulldog", 10, 6, 7, 80),
        new("pit-bull", "Dog", "Pit Bull", 11, 5, 5, 70),
        new("siamese", "Cat", "Siamese", 15, 9, 4, 90),
        new("persian", "Cat", "Persian", 14, 8, 6, 85),
        new("maine-coon", "Cat", "Maine Coon", 16, 7, 5, 80),
        new("bengal", "Cat", "Bengal", 12, 6, 5, 75),
        new("sphynx", "Cat", "Sphynx", 13, 5, 7, 70),
        new("parakeet", "Bird", "Parakeet", 8, 7, 3, 25),
        new("canary", "Bird", "Canary", 10, 6, 2, 20),
        new("cockatiel", "Bird", "Cockatiel", 12, 8, 3, 30),
        new("macaw", "Bird", "Macaw", 50, 9, 8, 120),
        new("lovebird", "Bird", "Lovebird", 15, 5, 3, 15),
        new("goldfish", "Fish", "Goldfish", 10, 5, 2, 5),
        new("betta", "Fish", "Betta", 5, 6, 1, 6),
        new("guppy", "Fish", "Guppy", 3, 4, 1, 4),
        new("angelfish", "Fish", "Angelfish", 8, 7, 2, 8),
        new("clownfish", "Fish", "Clownfish", 6, 8, 3, 10)
    ];
}

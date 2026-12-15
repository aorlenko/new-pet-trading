namespace TradingPets.Api.Identity;

public sealed record TraderIdentity(string TraderId, string DisplayName);

public static class ExerciseTraders
{
    private static readonly ExerciseAccount[] Accounts =
    [
        new("trader-a", "pet-a", new("trader-a", "Trader A")),
        new("trader-b", "pet-b", new("trader-b", "Trader B")),
        new("trader-c", "pet-c", new("trader-c", "Trader C")),
    ];

    public static IReadOnlyList<TraderIdentity> All { get; } =
        Array.AsReadOnly(Accounts.Select(account => account.Trader).ToArray());

    internal static TraderIdentity? CheckCredentials(string? username, string? password) =>
        Accounts.FirstOrDefault(account => account.Username == username && account.Password == password)?.Trader;

    private sealed record ExerciseAccount(string Username, string Password, TraderIdentity Trader);
}

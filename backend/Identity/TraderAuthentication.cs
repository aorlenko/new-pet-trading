using System.Security.Claims;

namespace TradingPets.Api.Identity;

public static class TraderAuthentication
{
    public const string Policy = "AuthenticatedTrader";
    internal const string Scheme = "TraderSession";
    internal const string CookieName = "trading-pets-session";

    /// <summary>
    /// Resolves the session's Trader in a handler protected by <see cref="Policy"/>.
    /// </summary>
    public static TraderIdentity? GetCurrentTrader(this ClaimsPrincipal user)
    {
        var identity = user.Identities.FirstOrDefault(candidate =>
            candidate.IsAuthenticated && candidate.AuthenticationType == Scheme);
        var traderId = identity?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return ExerciseTraders.All.FirstOrDefault(trader => trader.TraderId == traderId);
    }

    internal static ClaimsPrincipal CreatePrincipal(TraderIdentity trader) => new(
        new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, trader.TraderId)], Scheme));
}

namespace TradingPets.Api.Refresh;

public enum RefreshResource
{
    NewSupply,
    TraderPanel,
    PetLifecycle,
    MarketView,
    PetAnalysis,
    OwnBids,
    SellerActiveBid,
    Notifications,
    Leaderboard,
}

public sealed class RefreshSignal
{
    private readonly HashSet<string>? traderIds;

    private RefreshSignal(RefreshResource resource, HashSet<string>? traderIds)
    {
        Resource = resource;
        this.traderIds = traderIds;
    }

    public RefreshResource Resource { get; }

    /// <summary>
    /// Use for changes visible to every authenticated Trader. For lifecycle or
    /// analysis, the capability must establish that listing visibility applies.
    /// </summary>
    public static RefreshSignal ForAllTraders(RefreshResource resource)
    {
        if (resource is not (RefreshResource.NewSupply or RefreshResource.PetLifecycle
            or RefreshResource.MarketView or RefreshResource.PetAnalysis or RefreshResource.Leaderboard))
        {
            throw new ArgumentOutOfRangeException(nameof(resource), "This selector requires explicit recipients.");
        }

        return new(resource, null);
    }

    /// <summary>
    /// Use IDs derived from server-side ownership or visibility rules, including
    /// Traders whose previously authorized view must refresh after access changes.
    /// </summary>
    public static RefreshSignal ForTraders(RefreshResource resource, params string[] traderIds)
    {
        if (!Enum.IsDefined(resource))
        {
            throw new ArgumentOutOfRangeException(nameof(resource));
        }

        return new(resource, new HashSet<string>(traderIds, StringComparer.Ordinal));
    }

    internal bool IsVisibleTo(string traderId) => traderIds is null || traderIds.Contains(traderId);
}

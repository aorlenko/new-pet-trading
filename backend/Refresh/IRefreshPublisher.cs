namespace TradingPets.Api.Refresh;

/// <summary>Publish selector-only invalidations after the owning transaction commits.</summary>
public interface IRefreshPublisher
{
    void PublishCommitted(params RefreshSignal[] signals);
}

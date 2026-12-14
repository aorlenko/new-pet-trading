namespace TradingPets.Api.FeatureRegistration;

/// <summary>
/// Register with dependency injection to run in a startup scope before the host
/// accepts requests. Lower orders run first and ties follow registration order.
/// </summary>
public interface IBackendStartupTask
{
    int Order { get; }

    Task RunAsync(CancellationToken cancellationToken);
}

namespace TradingPets.Api.ValuationScheduling;

/// <summary>
/// Register one implementation as a scoped service from the valuation feature.
/// The scheduler creates a fresh dependency injection scope for each invocation.
/// </summary>
public interface IValuationJob
{
    Task RunAsync(CancellationToken cancellationToken);
}

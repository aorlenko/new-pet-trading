using System.Collections.Concurrent;
using System.Text.Json;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;
using TradingPets.Api.Refresh;

namespace TradingPets.Testing;

// Features register in name order, so this replaces the publisher from TradingPets.Api.Refresh.
internal sealed class RecordedRefresh : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        if (configuration.GetValue<bool>("RecordRefresh"))
            services.AddSingleton<IRefreshPublisher, Recorder>();
    }

    // Return and clear the recorded calls, each as the selectors visible to Traders A, B and C.
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        if (endpoints.ServiceProvider.GetRequiredService<IRefreshPublisher>() is Recorder recorder)
        {
            endpoints.MapGet("/test/publishes", () => recorder.Drain());
            endpoints.MapPost("/test/fail-refresh", () => { recorder.FailRefresh = true; });
        }
    }

    private sealed class Recorder(RefreshHub hub) : IRefreshPublisher
    {
        private readonly ConcurrentQueue<RefreshSignal[]> calls = new();

        public bool FailRefresh { get; set; }

        public void PublishCommitted(params RefreshSignal[] signals)
        {
            if (FailRefresh) throw new InvalidOperationException("Simulated refresh failure");
            calls.Enqueue(signals);
            hub.PublishCommitted(signals);
        }

        public string[][][] Drain()
        {
            var result = new List<string[][]>();
            while (calls.TryDequeue(out var signals))
            {
                result.Add(ExerciseTraders.All.Select(trader => signals
                    .Where(signal => signal.IsVisibleTo(trader.TraderId))
                    .Select(signal => JsonNamingPolicy.CamelCase.ConvertName(signal.Resource.ToString()))
                    .Distinct().Order(StringComparer.Ordinal).ToArray()).ToArray());
            }

            return result.ToArray();
        }
    }
}

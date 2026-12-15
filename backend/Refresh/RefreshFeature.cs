using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.Features;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;

namespace TradingPets.Api.Refresh;

internal sealed class RefreshFeature : IBackendFeature
{
    private static readonly JsonSerializerOptions EventJson = new()
    {
        Converters = { new JsonStringEnumConverter<RefreshResource>(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<RefreshHub>();
        services.AddSingleton<IRefreshPublisher>(provider => provider.GetRequiredService<RefreshHub>());
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/v1/refresh", StreamAsync)
            .RequireAuthorization(TraderAuthentication.Policy);

    private static async Task StreamAsync(HttpContext context, RefreshHub hub, IHostApplicationLifetime lifetime)
    {
        var auth = await context.AuthenticateAsync(TraderAuthentication.Scheme);
        using var session = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted, lifetime.ApplicationStopping);

        if (auth.Properties?.ExpiresUtc is { } expiresAt)
        {
            var remaining = expiresAt - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            session.CancelAfter(remaining);
        }

        using var subscription = hub.Subscribe(context.User.GetCurrentTrader()!.TraderId);
        var cancellation = session.Token;
        var response = context.Response;
        context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-store";

        try
        {
            await response.WriteAsync(": connected\n\n", cancellation);
            await response.Body.FlushAsync(cancellation);

            await foreach (var resources in subscription.Reader.ReadAllAsync(cancellation))
            {
                var json = JsonSerializer.Serialize(new { resources }, EventJson);
                await response.WriteAsync($"event: refresh\ndata: {json}\n\n", cancellation);
                await response.Body.FlushAsync(cancellation);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // The browser disconnected or the authenticated stream ended.
        }
    }
}

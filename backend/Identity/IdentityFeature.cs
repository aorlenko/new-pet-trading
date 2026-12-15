using Microsoft.AspNetCore.Authentication;
using TradingPets.Api.FeatureRegistration;

namespace TradingPets.Api.Identity;

internal sealed class IdentityFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddAuthentication()
            .AddCookie(TraderAuthentication.Scheme, options =>
            {
                options.Cookie.Name = TraderAuthentication.CookieName;
                options.Cookie.Path = "/api";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.SlidingExpiration = false;
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            });
        services.AddAuthorizationBuilder()
            .AddPolicy(TraderAuthentication.Policy, policy => policy
                .AddAuthenticationSchemes(TraderAuthentication.Scheme)
                .RequireAuthenticatedUser()
                .RequireAssertion(context => context.User.GetCurrentTrader() is not null));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var session = endpoints.MapGroup("/api/v1/identity/session")
            .AddEndpointFilter(async (context, next) =>
            {
                context.HttpContext.Response.Headers.CacheControl = "no-store";
                return await next(context);
            });

        session.MapPost("", SignInAsync).AllowAnonymous();
        session.MapGet("", (HttpContext context) => TypedResults.Ok(context.User.GetCurrentTrader()!))
            .RequireAuthorization(TraderAuthentication.Policy);
        session.MapDelete("", (Delegate)SignOutAsync).RequireAuthorization(TraderAuthentication.Policy);
    }

    private static async Task<IResult> SignInAsync(SignInRequest request, HttpContext context)
    {
        var trader = ExerciseTraders.CheckCredentials(request.Username, request.Password);
        if (trader is null)
        {
            return TypedResults.Unauthorized();
        }

        await context.SignInAsync(TraderAuthentication.Scheme, TraderAuthentication.CreatePrincipal(trader));
        return TypedResults.Ok(trader);
    }

    private static async Task<IResult> SignOutAsync(HttpContext context)
    {
        await context.SignOutAsync(TraderAuthentication.Scheme);
        return TypedResults.NoContent();
    }

    private sealed record SignInRequest(string? Username, string? Password);
}

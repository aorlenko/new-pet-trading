using Microsoft.EntityFrameworkCore;
using TradingPets.Api.FeatureRegistration;

namespace TradingPets.Api.Persistence;

internal sealed class PersistenceFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<TradingPetsDbContext>(options =>
            options.UseSqlite(GetConnectionString(configuration)));
        services.AddScoped<IBackendStartupTask, MigrateDatabase>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
    }

    internal static string GetConnectionString(IConfiguration configuration)
    {
        return configuration.GetConnectionString("TradingPets") ?? "Data Source=trading-pets.db";
    }
}

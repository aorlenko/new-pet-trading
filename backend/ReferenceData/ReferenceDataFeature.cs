using Microsoft.EntityFrameworkCore;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Persistence;

namespace TradingPets.Api.ReferenceData;

internal sealed class ReferenceDataFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddCapabilityMigrations<ReferenceDataMigrationContext>("ReferenceData");
        services.AddScoped<IBackendStartupTask, SeedBreedDictionary>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
    }
}

internal sealed class ReferenceDataMigrationContext(DbContextOptions<ReferenceDataMigrationContext> options)
    : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new BreedMapping());
        modelBuilder.ApplyConfiguration(new BreedSupplyMapping());
    }
}

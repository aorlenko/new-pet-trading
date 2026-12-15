using Microsoft.EntityFrameworkCore;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Persistence;
using TradingPets.Api.ReferenceData;

namespace TradingPets.Api.Pets;

internal sealed class PetPersistenceFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddCapabilityMigrations<PetMigrationContext>("Pets", typeof(ReferenceDataMigrationContext));
        services.AddScoped<PetOperations>();
        services.AddScoped<PetLifecycleSnapshots>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
    }
}

internal sealed class PetMigrationContext(DbContextOptions<PetMigrationContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new BreedMapping());
        modelBuilder.Entity<Breed>().ToTable("Breeds", table => table.ExcludeFromMigrations());
        modelBuilder.ApplyConfiguration(new PetMapping());
    }
}

using Microsoft.EntityFrameworkCore;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Persistence;

namespace TradingPets.Api.Accounts;

internal sealed class AccountsFeature : IBackendFeature
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddCapabilityMigrations<AccountsMigrationContext>("Accounts");
        services.AddScoped<IBackendStartupTask, InitializeTraderCash>();
        services.AddScoped<TraderCashOperations>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
    }
}

internal sealed class AccountsMigrationContext(DbContextOptions<AccountsMigrationContext> options)
    : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfiguration(new AccountMapping());
}

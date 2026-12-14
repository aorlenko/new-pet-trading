using Microsoft.EntityFrameworkCore;

namespace TradingPets.Api.Persistence;

public static class CapabilityMigrations
{
    /// <summary>
    /// Registers a capability's migration context from its backend feature. Keep
    /// migrations and the model snapshot associated with TContext beside the
    /// owning capability. Use a stable, unique name for its history table suffix.
    /// Prerequisites are the other migration context types this set depends on.
    /// </summary>
    public static IServiceCollection AddCapabilityMigrations<TContext>(
        this IServiceCollection services, string name, params Type[] prerequisites)
        where TContext : DbContext
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var historyTable = $"__TradingPetsMigrations_{name}";
        services.AddDbContext<TContext>((provider, options) =>
        {
            var configuration = provider.GetRequiredService<IConfiguration>();
            options.UseSqlite(
                PersistenceFeature.GetConnectionString(configuration),
                sqlite => sqlite.MigrationsHistoryTable(historyTable));
        });
        services.AddSingleton(new MigrationSet(typeof(TContext), historyTable, prerequisites.ToArray()));
        return services;
    }
}

internal sealed record MigrationSet(Type ContextType, string HistoryTable, Type[] Prerequisites);

using Microsoft.EntityFrameworkCore;
using TradingPets.Api.FeatureRegistration;

namespace TradingPets.Api.Persistence;

internal sealed class MigrateDatabase(
    TradingPetsDbContext database,
    IEnumerable<MigrationSet> migrationSets,
    IServiceProvider services) : IBackendStartupTask
{
    // Reserve the first startup order for schema changes. Bootstrap runs afterward.
    public int Order => int.MinValue;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var orderedSets = OrderMigrationSets();

        await database.Database.OpenConnectionAsync(cancellationToken);
        await database.Database.CloseConnectionAsync();

        foreach (var set in orderedSets)
        {
            var context = (DbContext)services.GetRequiredService(set.ContextType);
            await context.Database.MigrateAsync(cancellationToken);
        }
    }

    private List<MigrationSet> OrderMigrationSets()
    {
        var setsByContext = new Dictionary<Type, MigrationSet>();
        var historyTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var set in migrationSets)
        {
            if (set.ContextType == typeof(TradingPetsDbContext) || !setsByContext.TryAdd(set.ContextType, set))
            {
                throw new InvalidOperationException($"Invalid or duplicate migration context: {set.ContextType}.");
            }

            if (!historyTables.Add(set.HistoryTable))
            {
                throw new InvalidOperationException($"Duplicate migration history table: {set.HistoryTable}.");
            }
        }

        var ordered = new List<MigrationSet>();
        var visiting = new HashSet<Type>();
        var visited = new HashSet<Type>();
        foreach (var context in setsByContext.Keys)
        {
            Visit(context);
        }

        return ordered;

        void Visit(Type context)
        {
            if (visited.Contains(context))
            {
                return;
            }

            if (!setsByContext.TryGetValue(context, out var set))
            {
                throw new InvalidOperationException($"Unregistered prerequisite migration context: {context}.");
            }

            if (!visiting.Add(context))
            {
                throw new InvalidOperationException($"Migration prerequisite cycle at: {context}.");
            }

            foreach (var prerequisite in set.Prerequisites)
            {
                Visit(prerequisite);
            }

            visiting.Remove(context);
            visited.Add(context);
            ordered.Add(set);
        }
    }
}

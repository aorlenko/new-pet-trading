using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace TradingPets.Api.Persistence;

/// <summary>
/// The scoped runtime context. Add capability mappings as parameterless
/// IEntityTypeConfiguration implementations in the API assembly.
/// </summary>
public sealed class TradingPetsDbContext(DbContextOptions<TradingPetsDbContext> options)
    : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TradingPetsDbContext).Assembly);
    }

    /// <summary>
    /// Starts a transaction on the scoped context. Save changes and explicitly commit
    /// or roll back the returned transaction. Dispose the scope after a rollback
    /// before retrying so a new command starts with an empty change tracker.
    /// </summary>
    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        return Database.BeginTransactionAsync(cancellationToken);
    }
}

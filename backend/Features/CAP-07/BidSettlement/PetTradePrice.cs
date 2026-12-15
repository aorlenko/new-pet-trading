using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingPets.Api.Pets;
using TradingPets.Api.ReferenceData;

namespace TradingPets.Api.Bids;

/// <summary>The latest completed secondary-market price by pet ID. An untraded pet has no row.</summary>
public sealed class PetTradePrice
{
    public required string PetId { get; init; }
    public decimal Price { get; internal set; }
}

internal sealed class PetTradePriceMapping : IEntityTypeConfiguration<PetTradePrice>
{
    public void Configure(EntityTypeBuilder<PetTradePrice> builder)
    {
        builder.ToTable("PetTradePrices");
        builder.HasKey(price => price.PetId);
        builder.Property(price => price.PetId).ValueGeneratedNever();
        builder.HasOne<Pet>().WithOne().HasForeignKey<PetTradePrice>(price => price.PetId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TradePriceMigrationContext(DbContextOptions<TradePriceMigrationContext> options)
    : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new BreedMapping());
        modelBuilder.Entity<Breed>().ToTable("Breeds", table => table.ExcludeFromMigrations());
        modelBuilder.ApplyConfiguration(new PetMapping());
        modelBuilder.Entity<Pet>().ToTable("Pets", table => table.ExcludeFromMigrations());
        modelBuilder.ApplyConfiguration(new PetTradePriceMapping());
    }
}

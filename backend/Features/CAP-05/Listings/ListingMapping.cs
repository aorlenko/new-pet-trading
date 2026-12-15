using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingPets.Api.Pets;
using TradingPets.Api.ReferenceData;

namespace TradingPets.Api.Listings;

internal sealed class ListingMapping : IEntityTypeConfiguration<Listing>
{
    public void Configure(EntityTypeBuilder<Listing> builder)
    {
        builder.ToTable("Listings", table =>
            table.HasCheckConstraint("CK_Listings_PositivePrice", "CAST(AskingPrice AS NUMERIC) > 0"));
        builder.HasKey(listing => listing.ListingId);
        builder.Property(listing => listing.ListingId).ValueGeneratedNever();
        builder.Property(listing => listing.ListedAt).HasConversion(
            time => time.UtcTicks, ticks => new DateTimeOffset(ticks, TimeSpan.Zero));
        builder.HasIndex(listing => listing.PetId).IsUnique().HasFilter("IsActive = 1");
        builder.HasOne<Pet>().WithMany().HasForeignKey(listing => listing.PetId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ListingMigrationContext(DbContextOptions<ListingMigrationContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new BreedMapping());
        modelBuilder.Entity<Breed>().ToTable("Breeds", table => table.ExcludeFromMigrations());
        modelBuilder.ApplyConfiguration(new PetMapping());
        modelBuilder.Entity<Pet>().ToTable("Pets", table => table.ExcludeFromMigrations());
        modelBuilder.ApplyConfiguration(new ListingMapping());
    }
}

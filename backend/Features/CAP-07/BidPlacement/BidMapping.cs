using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingPets.Api.Listings;
using TradingPets.Api.Pets;
using TradingPets.Api.ReferenceData;

namespace TradingPets.Api.Bids;

internal sealed class BidMapping : IEntityTypeConfiguration<Bid>
{
    internal const string ActiveBidFilter = "Status = 'Active'";
    internal const string NonnegativeAmount = "CAST(Amount AS NUMERIC) >= 0";

    public void Configure(EntityTypeBuilder<Bid> builder)
    {
        builder.ToTable("Bids", table => table.HasCheckConstraint("CK_Bids_NonnegativeAmount", NonnegativeAmount));
        builder.HasKey(bid => bid.BidId);
        builder.Property(bid => bid.BidId).ValueGeneratedNever();
        builder.Property(bid => bid.Status).HasConversion<string>();
        builder.HasIndex(bid => bid.PetId).IsUnique().HasFilter(ActiveBidFilter);
        builder.HasIndex(bid => new { bid.ListingId, bid.Status });
        builder.HasIndex(bid => bid.BuyerId);
        builder.HasOne<Listing>().WithMany().HasForeignKey(bid => bid.ListingId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class BidMigrationContext(DbContextOptions<BidMigrationContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new BreedMapping());
        modelBuilder.Entity<Breed>().ToTable("Breeds", table => table.ExcludeFromMigrations());
        modelBuilder.ApplyConfiguration(new PetMapping());
        modelBuilder.Entity<Pet>().ToTable("Pets", table => table.ExcludeFromMigrations());
        modelBuilder.ApplyConfiguration(new ListingMapping());
        modelBuilder.Entity<Listing>().ToTable("Listings", table => table.ExcludeFromMigrations());
        modelBuilder.ApplyConfiguration(new BidMapping());
    }
}

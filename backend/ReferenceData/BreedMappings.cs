using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TradingPets.Api.ReferenceData;

internal sealed class BreedMapping : IEntityTypeConfiguration<Breed>
{
    public void Configure(EntityTypeBuilder<Breed> builder)
    {
        builder.ToTable("Breeds");
        builder.HasKey(breed => breed.Id);
    }
}

internal sealed class BreedSupplyMapping : IEntityTypeConfiguration<BreedSupply>
{
    public void Configure(EntityTypeBuilder<BreedSupply> builder)
    {
        builder.ToTable("BreedSupply");
        builder.HasKey(supply => supply.BreedId);
        builder.HasOne<Breed>().WithOne().HasForeignKey<BreedSupply>(supply => supply.BreedId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TradingPets.Api.ReferenceData;

namespace TradingPets.Api.Pets;

internal sealed class PetMapping : IEntityTypeConfiguration<Pet>
{
    internal const string MetricBounds =
        "CAST(Health AS NUMERIC) BETWEEN 0 AND 100 AND CAST(Desirability AS NUMERIC) BETWEEN 1 AND 10";

    public void Configure(EntityTypeBuilder<Pet> builder)
    {
        builder.ToTable("Pets", table => table.HasCheckConstraint("CK_Pets_MetricBounds", MetricBounds));
        builder.HasKey(pet => pet.Id);
        builder.Property(pet => pet.Id).ValueGeneratedNever();
        builder.Property(pet => pet.CreatedAt);
        builder.Property(pet => pet.OwnerId).IsConcurrencyToken();
        builder.HasIndex(pet => pet.OwnerId);
        builder.HasOne<Breed>().WithMany().HasForeignKey(pet => pet.BreedId).OnDelete(DeleteBehavior.Restrict);
    }
}

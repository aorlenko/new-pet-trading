using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TradingPets.Api.Pets.Migrations;

[DbContext(typeof(PetMigrationContext))]
[Migration("20261215010000_CreatePets")]
internal sealed class CreatePets : Migration
{
    private const string MetricBounds =
        "CAST(Health AS NUMERIC) BETWEEN 0 AND 100 AND CAST(Desirability AS NUMERIC) BETWEEN 1 AND 10";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Pets",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", nullable: false),
                BreedId = table.Column<string>(type: "TEXT", nullable: false),
                OwnerId = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                Health = table.Column<decimal>(type: "TEXT", nullable: false),
                Desirability = table.Column<decimal>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Pets", row => row.Id);
                table.ForeignKey("FK_Pets_Breeds_BreedId", row => row.BreedId, "Breeds", "Id",
                    onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("CK_Pets_MetricBounds", MetricBounds);
            });

        migrationBuilder.CreateIndex("IX_Pets_BreedId", "Pets", "BreedId");
        migrationBuilder.CreateIndex("IX_Pets_OwnerId", "Pets", "OwnerId");
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("Pets");

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildInitialModel(modelBuilder);

    internal static void BuildInitialModel(ModelBuilder modelBuilder)
    {
        const string breed = "TradingPets.Api.ReferenceData.Breed";
        const string pet = "TradingPets.Api.Pets.Pet";
        modelBuilder.HasAnnotation("ProductVersion", "10.0.16");

        modelBuilder.Entity(breed, entity =>
        {
            entity.Property<string>("Id").HasColumnType("TEXT");
            entity.Property<string>("Type").IsRequired().HasColumnType("TEXT");
            entity.Property<string>("Name").IsRequired().HasColumnType("TEXT");
            entity.Property<int>("LifespanYears").HasColumnType("INTEGER");
            entity.Property<int>("InitialDesirability").HasColumnType("INTEGER");
            entity.Property<decimal>("MaintenanceCost").HasColumnType("TEXT");
            entity.Property<decimal>("RetailPrice").HasColumnType("TEXT");
            entity.Property<int>("InitialHealth").HasColumnType("INTEGER");
            entity.Property<int>("InitialAgeYears").HasColumnType("INTEGER");
            entity.HasKey("Id");
            entity.ToTable("Breeds", table => table.ExcludeFromMigrations());
        });

        modelBuilder.Entity(pet, entity =>
        {
            entity.Property<string>("Id").ValueGeneratedNever().HasColumnType("TEXT");
            entity.Property<string>("BreedId").IsRequired().HasColumnType("TEXT");
            entity.Property<string>("OwnerId").IsRequired().IsConcurrencyToken().HasColumnType("TEXT");
            entity.Property<DateTimeOffset>("CreatedAt").HasColumnType("TEXT");
            entity.Property<decimal>("Health").HasColumnType("TEXT");
            entity.Property<decimal>("Desirability").HasColumnType("TEXT");
            entity.HasKey("Id");
            entity.HasIndex("BreedId");
            entity.HasIndex("OwnerId");
            entity.ToTable("Pets", table => table.HasCheckConstraint("CK_Pets_MetricBounds", MetricBounds));
            entity.HasOne(breed).WithMany().HasForeignKey("BreedId").OnDelete(DeleteBehavior.Restrict).IsRequired();
        });
    }
}

[DbContext(typeof(PetMigrationContext))]
internal sealed class PetModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder) => CreatePets.BuildInitialModel(modelBuilder);
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TradingPets.Api.ReferenceData.Migrations;

[DbContext(typeof(ReferenceDataMigrationContext))]
[Migration("20261214000000_CreateBreedReferenceData")]
internal sealed class CreateBreedReferenceData : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Breeds",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", nullable: false),
                Type = table.Column<string>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                LifespanYears = table.Column<int>(type: "INTEGER", nullable: false),
                InitialDesirability = table.Column<int>(type: "INTEGER", nullable: false),
                MaintenanceCost = table.Column<decimal>(type: "TEXT", nullable: false),
                RetailPrice = table.Column<decimal>(type: "TEXT", nullable: false),
                InitialHealth = table.Column<int>(type: "INTEGER", nullable: false),
                InitialAgeYears = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_Breeds", row => row.Id));

        migrationBuilder.CreateTable(
            name: "BreedSupply",
            columns: table => new
            {
                BreedId = table.Column<string>(type: "TEXT", nullable: false),
                Remaining = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BreedSupply", row => row.BreedId);
                table.ForeignKey("FK_BreedSupply_Breeds_BreedId", row => row.BreedId, "Breeds", "Id",
                    onDelete: ReferentialAction.Restrict);
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("BreedSupply");
        migrationBuilder.DropTable("Breeds");
    }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildInitialModel(modelBuilder);

    internal static void BuildInitialModel(ModelBuilder modelBuilder)
    {
        const string breed = "TradingPets.Api.ReferenceData.Breed";
        const string supply = "TradingPets.Api.ReferenceData.BreedSupply";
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
            entity.ToTable("Breeds");
        });

        modelBuilder.Entity(supply, entity =>
        {
            entity.Property<string>("BreedId").HasColumnType("TEXT");
            entity.Property<int>("Remaining").HasColumnType("INTEGER");
            entity.HasKey("BreedId");
            entity.ToTable("BreedSupply");
            entity.HasOne(breed).WithOne().HasForeignKey(supply, "BreedId")
                .OnDelete(DeleteBehavior.Restrict).IsRequired();
        });
    }
}

[DbContext(typeof(ReferenceDataMigrationContext))]
internal sealed class ReferenceDataModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder) =>
        CreateBreedReferenceData.BuildInitialModel(modelBuilder);
}

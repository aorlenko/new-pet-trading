using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TradingPets.Api.Pets.Migrations;

namespace TradingPets.Api.Bids.Migrations;

[DbContext(typeof(TradePriceMigrationContext))]
[Migration("20261215170000_CreatePetTradePrices")]
internal sealed class CreatePetTradePrices : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.CreateTable(
            name: "PetTradePrices",
            columns: table => new
            {
                PetId = table.Column<string>(type: "TEXT", nullable: false),
                Price = table.Column<decimal>(type: "TEXT", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PetTradePrices", row => row.PetId);
                table.ForeignKey("FK_PetTradePrices_Pets_PetId", row => row.PetId, "Pets", "Id",
                    onDelete: ReferentialAction.Cascade);
            });

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("PetTradePrices");

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildInitialModel(modelBuilder);

    internal static void BuildInitialModel(ModelBuilder modelBuilder)
    {
        const string pet = "TradingPets.Api.Pets.Pet";
        CreatePets.BuildInitialModel(modelBuilder);
        modelBuilder.Entity(pet).ToTable("Pets", table => table.ExcludeFromMigrations());
        modelBuilder.Entity("TradingPets.Api.Bids.PetTradePrice", entity =>
        {
            entity.Property<string>("PetId").ValueGeneratedNever().HasColumnType("TEXT");
            entity.Property<decimal>("Price").HasColumnType("TEXT");
            entity.HasKey("PetId");
            entity.ToTable("PetTradePrices");
            entity.HasOne(pet).WithOne().HasForeignKey("TradingPets.Api.Bids.PetTradePrice", "PetId")
                .OnDelete(DeleteBehavior.Cascade).IsRequired();
        });
    }
}

[DbContext(typeof(TradePriceMigrationContext))]
internal sealed class TradePriceModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder) => CreatePetTradePrices.BuildInitialModel(modelBuilder);
}

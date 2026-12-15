using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TradingPets.Api.Pets.Migrations;

namespace TradingPets.Api.Listings.Migrations;

[DbContext(typeof(ListingMigrationContext))]
[Migration("20261215020000_CreateListings")]
internal sealed class CreateListings : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Listings",
            columns: table => new
            {
                ListingId = table.Column<string>(type: "TEXT", nullable: false),
                PetId = table.Column<string>(type: "TEXT", nullable: false),
                SellerId = table.Column<string>(type: "TEXT", nullable: false),
                AskingPrice = table.Column<decimal>(type: "TEXT", nullable: false),
                ListedAt = table.Column<long>(type: "INTEGER", nullable: false),
                IsActive = table.Column<bool>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Listings", row => row.ListingId);
                table.ForeignKey("FK_Listings_Pets_PetId", row => row.PetId, "Pets", "Id",
                    onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("CK_Listings_PositivePrice", "CAST(AskingPrice AS NUMERIC) > 0");
            });
        migrationBuilder.CreateIndex("IX_Listings_PetId", "Listings", "PetId", unique: true, filter: "IsActive = 1");
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("Listings");

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildInitialModel(modelBuilder);

    internal static void BuildInitialModel(ModelBuilder modelBuilder)
    {
        const string pet = "TradingPets.Api.Pets.Pet";
        CreatePets.BuildInitialModel(modelBuilder);
        modelBuilder.Entity(pet).ToTable("Pets", table => table.ExcludeFromMigrations());
        modelBuilder.Entity("TradingPets.Api.Listings.Listing", entity =>
        {
            entity.Property<string>("ListingId").ValueGeneratedNever().HasColumnType("TEXT");
            entity.Property<string>("PetId").IsRequired().HasColumnType("TEXT");
            entity.Property<string>("SellerId").IsRequired().HasColumnType("TEXT");
            entity.Property<decimal>("AskingPrice").HasColumnType("TEXT");
            entity.Property<long>("ListedAt").HasColumnType("INTEGER");
            entity.Property<bool>("IsActive").HasColumnType("INTEGER");
            entity.HasKey("ListingId");
            entity.HasIndex("PetId").IsUnique().HasFilter("IsActive = 1");
            entity.ToTable("Listings", table =>
                table.HasCheckConstraint("CK_Listings_PositivePrice", "CAST(AskingPrice AS NUMERIC) > 0"));
            entity.HasOne(pet).WithMany().HasForeignKey("PetId").OnDelete(DeleteBehavior.Restrict).IsRequired();
        });
    }
}

[DbContext(typeof(ListingMigrationContext))]
internal sealed class ListingModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder) => CreateListings.BuildInitialModel(modelBuilder);
}

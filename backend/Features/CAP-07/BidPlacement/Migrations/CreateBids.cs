using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TradingPets.Api.Listings.Migrations;

namespace TradingPets.Api.Bids.Migrations;

[DbContext(typeof(BidMigrationContext))]
[Migration("20261215160000_CreateBids")]
internal sealed class CreateBids : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Bids",
            columns: table => new
            {
                BidId = table.Column<string>(type: "TEXT", nullable: false),
                ListingId = table.Column<string>(type: "TEXT", nullable: false),
                PetId = table.Column<string>(type: "TEXT", nullable: false),
                BuyerId = table.Column<string>(type: "TEXT", nullable: false),
                Amount = table.Column<decimal>(type: "TEXT", nullable: false),
                Status = table.Column<string>(type: "TEXT", nullable: false),
                Reason = table.Column<string>(type: "TEXT", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Bids", row => row.BidId);
                table.ForeignKey("FK_Bids_Listings_ListingId", row => row.ListingId, "Listings", "ListingId",
                    onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("CK_Bids_NonnegativeAmount", "CAST(Amount AS NUMERIC) >= 0");
            });
        migrationBuilder.CreateIndex("IX_Bids_PetId", "Bids", "PetId", unique: true, filter: "Status = 'Active'");
        migrationBuilder.CreateIndex("IX_Bids_ListingId_Status", "Bids", new[] { "ListingId", "Status" });
        migrationBuilder.CreateIndex("IX_Bids_BuyerId", "Bids", "BuyerId");
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("Bids");

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildInitialModel(modelBuilder);

    internal static void BuildInitialModel(ModelBuilder modelBuilder)
    {
        const string listing = "TradingPets.Api.Listings.Listing";
        CreateListings.BuildInitialModel(modelBuilder);
        modelBuilder.Entity(listing).ToTable("Listings", table => table.ExcludeFromMigrations());
        modelBuilder.Entity("TradingPets.Api.Bids.Bid", entity =>
        {
            entity.Property<string>("BidId").ValueGeneratedNever().HasColumnType("TEXT");
            entity.Property<string>("ListingId").IsRequired().HasColumnType("TEXT");
            entity.Property<string>("PetId").IsRequired().HasColumnType("TEXT");
            entity.Property<string>("BuyerId").IsRequired().HasColumnType("TEXT");
            entity.Property<decimal>("Amount").HasColumnType("TEXT");
            entity.Property<string>("Status").IsRequired().HasColumnType("TEXT");
            entity.Property<string>("Reason").HasColumnType("TEXT");
            entity.HasKey("BidId");
            entity.HasIndex("PetId").IsUnique().HasFilter("Status = 'Active'");
            entity.HasIndex("ListingId", "Status");
            entity.HasIndex("BuyerId");
            entity.ToTable("Bids", table =>
                table.HasCheckConstraint("CK_Bids_NonnegativeAmount", "CAST(Amount AS NUMERIC) >= 0"));
            entity.HasOne(listing).WithMany().HasForeignKey("ListingId").OnDelete(DeleteBehavior.Restrict).IsRequired();
        });
    }
}

[DbContext(typeof(BidMigrationContext))]
internal sealed class BidModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder) => CreateBids.BuildInitialModel(modelBuilder);
}

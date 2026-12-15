using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TradingPets.Api.Notifications.Migrations;

[DbContext(typeof(NotificationMigrationContext))]
[Migration("20261215000000_CreateBidNotices")]
internal sealed class CreateBidNotices : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BidNotices",
            columns: table => new
            {
                Sequence = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                NotificationId = table.Column<string>(type: "TEXT", nullable: false),
                RecipientId = table.Column<string>(type: "TEXT", nullable: false),
                OccurredAtUtcTicks = table.Column<long>(type: "INTEGER", nullable: false),
                Kind = table.Column<string>(type: "TEXT", nullable: false),
                PetId = table.Column<string>(type: "TEXT", nullable: false),
                Breed = table.Column<string>(type: "TEXT", nullable: false),
                Price = table.Column<decimal>(type: "TEXT", nullable: false),
                Counterparty = table.Column<string>(type: "TEXT", nullable: false),
                Message = table.Column<string>(type: "TEXT", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_BidNotices", row => row.Sequence));
        migrationBuilder.CreateIndex("IX_BidNotices_NotificationId", "BidNotices", "NotificationId", unique: true);
        migrationBuilder.CreateIndex("IX_BidNotices_RecipientId_OccurredAtUtcTicks_Sequence", "BidNotices",
            new[] { "RecipientId", "OccurredAtUtcTicks", "Sequence" });
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("BidNotices");

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildInitialModel(modelBuilder);

    internal static void BuildInitialModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasAnnotation("ProductVersion", "10.0.16");
        modelBuilder.Entity("TradingPets.Api.Notifications.BidNotice", entity =>
        {
            entity.Property<long>("Sequence").ValueGeneratedOnAdd().HasColumnType("INTEGER");
            entity.Property<string>("NotificationId").IsRequired().HasColumnType("TEXT");
            entity.Property<string>("RecipientId").IsRequired().HasColumnType("TEXT");
            entity.Property<long>("OccurredAtUtcTicks").HasColumnType("INTEGER");
            entity.Property<string>("Kind").IsRequired().HasColumnType("TEXT");
            entity.Property<string>("PetId").IsRequired().HasColumnType("TEXT");
            entity.Property<string>("Breed").IsRequired().HasColumnType("TEXT");
            entity.Property<decimal>("Price").HasColumnType("TEXT");
            entity.Property<string>("Counterparty").IsRequired().HasColumnType("TEXT");
            entity.Property<string>("Message").IsRequired().HasColumnType("TEXT");
            entity.HasKey("Sequence");
            entity.HasIndex("NotificationId").IsUnique();
            entity.HasIndex("RecipientId", "OccurredAtUtcTicks", "Sequence");
            entity.ToTable("BidNotices");
        });
    }
}

[DbContext(typeof(NotificationMigrationContext))]
internal sealed class NotificationModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder) => CreateBidNotices.BuildInitialModel(modelBuilder);
}

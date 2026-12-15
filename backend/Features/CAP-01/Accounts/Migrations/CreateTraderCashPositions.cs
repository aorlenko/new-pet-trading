using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TradingPets.Api.Accounts.Migrations;

[DbContext(typeof(AccountsMigrationContext))]
[Migration("20261215000000_CreateTraderCashPositions")]
internal sealed class CreateTraderCashPositions : Migration
{
    private const string CashConstraint = "CAST(AvailableCash AS NUMERIC) >= 0 AND CAST(LockedCash AS NUMERIC) >= 0";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "TraderCashPositions",
            columns: table => new
            {
                TraderId = table.Column<string>(type: "TEXT", nullable: false),
                AvailableCash = table.Column<decimal>(type: "TEXT", nullable: false),
                LockedCash = table.Column<decimal>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TraderCashPositions", row => row.TraderId);
                table.CheckConstraint("CK_TraderCashPositions_NonnegativeCash", CashConstraint);
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("TraderCashPositions");

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildInitialModel(modelBuilder);

    internal static void BuildInitialModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasAnnotation("ProductVersion", "10.0.16");
        modelBuilder.Entity("TradingPets.Api.Accounts.TraderCashPosition", entity =>
        {
            entity.Property<string>("TraderId").HasColumnType("TEXT");
            entity.Property<decimal>("AvailableCash").HasColumnType("TEXT").IsConcurrencyToken();
            entity.Property<decimal>("LockedCash").HasColumnType("TEXT").IsConcurrencyToken();
            entity.HasKey("TraderId");
            entity.ToTable("TraderCashPositions",
                table => table.HasCheckConstraint("CK_TraderCashPositions_NonnegativeCash", CashConstraint));
        });
    }
}

[DbContext(typeof(AccountsMigrationContext))]
internal sealed class AccountsModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder) => CreateTraderCashPositions.BuildInitialModel(modelBuilder);
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TradingPets.Api.Accounts;

internal sealed class AccountMapping : IEntityTypeConfiguration<TraderCashPosition>
{
    private const string CashConstraint = "CAST(AvailableCash AS NUMERIC) >= 0 AND CAST(LockedCash AS NUMERIC) >= 0";

    public void Configure(EntityTypeBuilder<TraderCashPosition> builder)
    {
        builder.ToTable("TraderCashPositions",
            table => table.HasCheckConstraint("CK_TraderCashPositions_NonnegativeCash", CashConstraint));
        builder.HasKey(account => account.TraderId);
        builder.Property(account => account.AvailableCash).IsConcurrencyToken();
        builder.Property(account => account.LockedCash).IsConcurrencyToken();
    }
}

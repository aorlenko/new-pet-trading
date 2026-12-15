using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TradingPets.Api.Notifications;

internal sealed class BidNotice
{
    public long Sequence { get; set; }
    public required string NotificationId { get; init; }
    public required string RecipientId { get; init; }
    public required long OccurredAtUtcTicks { get; init; }
    public required string Kind { get; init; }
    public required string PetId { get; init; }
    public required string Breed { get; init; }
    public required decimal Price { get; init; }
    public required string Counterparty { get; init; }
    public required string Message { get; init; }
}

internal sealed class BidNoticeMapping : IEntityTypeConfiguration<BidNotice>
{
    public void Configure(EntityTypeBuilder<BidNotice> builder)
    {
        builder.ToTable("BidNotices");
        builder.HasKey(notice => notice.Sequence);
        builder.HasIndex(notice => notice.NotificationId).IsUnique();
        builder.HasIndex(notice => new { notice.RecipientId, notice.OccurredAtUtcTicks, notice.Sequence });
    }
}

internal sealed class NotificationMigrationContext(DbContextOptions<NotificationMigrationContext> options)
    : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfiguration(new BidNoticeMapping());
}

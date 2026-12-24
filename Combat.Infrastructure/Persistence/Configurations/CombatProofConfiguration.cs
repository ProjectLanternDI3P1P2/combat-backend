using Combat.Infrastructure.Persistence.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combat.Infrastructure.Persistence.Configurations;

public sealed class CombatProofConfiguration : IEntityTypeConfiguration<CombatProofRecord>
{
    public void Configure(EntityTypeBuilder<CombatProofRecord> builder)
    {
        builder.ToTable("CombatProofs");
        builder.HasKey(x => x.CombatId);
        builder.Property(x => x.CombatId).ValueGeneratedNever();
        builder
            .HasOne<CombatInstanceRecord>()
            .WithOne()
            .HasForeignKey<CombatProofRecord>(x => x.CombatId);
        builder.HasIndex(x => x.MessageId).IsUnique();
        builder.HasIndex(x => x.EvidenceMessageId).IsUnique();
        builder
            .HasIndex(x => new { x.EvidencePublishedAt, x.CombatId })
            .HasFilter("\"EvidencePayload\" IS NOT NULL AND \"EvidencePublishedAt\" IS NULL");
        builder.HasIndex(x => x.DungeonAcceptanceId).IsUnique();
        builder.HasIndex(x => x.RewardsConfirmationId).IsUnique();
        builder
            .HasIndex(x => x.CombatId)
            .HasFilter("\"Payload\" IS NOT NULL AND \"PublishedAt\" IS NULL");
    }
}
